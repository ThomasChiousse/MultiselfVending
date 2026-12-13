using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Vending.Application.Accounts;
using Vending.Application.Sales;
using Vending.Kiosk.Core.Infrastructure;

namespace Vending.Kiosk.Core.ViewModels;

/// <summary>
/// Customer accounts: login with the account's QR code (reader or screen keyboard), PIN before using the balance,
/// balance debits / credits after the sale. The session ends when the kiosk goes back to the home screen.
/// </summary>
public sealed partial class ShellViewModel
{
    private int _pinFailures;
    private bool _loggingIn;

    /// <summary>The logged-in customer; null for an anonymous order.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoggedIn), nameof(CustomerName), nameof(BalanceText))]
    private CustomerAccount? _customer;

    public bool AccountsEnabled => Context.Accounts is not null;
    public bool IsLoggedIn => Customer is not null;
    public string? CustomerName => Customer?.DisplayName;
    public string? BalanceText => Customer is { } c ? L.Money(c.Balance) : null;

    /// <summary>The customer typed their code (or the account has none): the balance can be used until the end of the visit.</summary>
    public bool BalanceUnlocked { get; private set; }

    /// <summary>Too many wrong codes: no balance for the rest of the visit.</summary>
    public bool BalanceLocked => _pinFailures >= Math.Max(1, Context.Options.Accounts.MaxPinAttempts);

    public int PinAttemptsLeft => Math.Max(0, Math.Max(1, Context.Options.Accounts.MaxPinAttempts) - _pinFailures);

    /// <summary>Part of the current order paid with the balance (chosen on the payment screen).</summary>
    public decimal BalancePart { get; set; }

    /// <summary>What the sale processors need to know about the customer (null when anonymous).</summary>
    public SaleCustomer? SaleCustomer => Customer is { } c ? new SaleCustomer(c.Id, BalanceUnlocked ? Math.Min(BalancePart, c.Balance) : 0) : null;

    /// <summary>A logged-in customer's age was checked when the account was created.</summary>
    public bool AgeVerified => IsLoggedIn;

    public void ShowLogin()
    {
        if (!AccountsEnabled) return;
        CloseOverlay();
        Touch();
        Current = new LoginViewModel(this);
    }

    public void ShowAccountTutorial()
    {
        CloseOverlay();
        Touch();
        Current = new AccountTutorialViewModel(this);
    }

    /// <summary>
    /// Logs in with the card number read from the QR code (or typed). On success the order starts (or goes on, with
    /// the cart kept); on failure <paramref name="onFailure"/> gets the text to show (a message box when null).
    /// </summary>
    public void LogIn(string code, Action<string>? onFailure = null)
    {
        if (Context.Accounts is not { } accounts || _loggingIn || string.IsNullOrWhiteSpace(code)) return;
        if (Customer is { } current && string.Equals(current.CardNumber, CustomerAccounts.NormalizeCard(code), StringComparison.Ordinal)) return;
        _loggingIn = true;
        Touch();
        _ = Task.Run(async () =>
        {
            LoginResult result;
            try
            {
                result = await accounts.LoginAsync(code).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // e.g. local database error: the customer can still buy without an account
            catch (Exception ex)
#pragma warning restore CA1031
            {
                Context.Log?.AccountProblem("login", ex.Message);
                result = new LoginResult(LoginStatus.DirectoryUnavailable);
            }
            Ui.Post(() =>
            {
                _loggingIn = false;
                OnLoginResult(result, onFailure);
            });
        });
    }

    private void OnLoginResult(LoginResult result, Action<string>? onFailure)
    {
        if (result.Status != LoginStatus.Success || result.Account is null)
        {
            var text = result.Status switch
            {
                LoginStatus.UnknownCard => L["Account.UnknownCard"],
                LoginStatus.NotVerified => L["Account.NotVerified"],
                _ => L["Account.Unavailable"],
            };
            if (onFailure is not null) onFailure(text);
            else ShowMessage(text);
            return;
        }
        Customer = result.Account;
        BalanceUnlocked = !result.Account.HasPin;
        BalancePart = 0;
        _pinFailures = 0;
        Context.Log?.CustomerLoggedIn(result.Account.Id, result.Account.Balance);

        var waiting = TakeActionWaitingForLogin();
        if (Cart is null) StartOrder();
        else if (Current is PaymentChoiceViewModel) ShowPaymentChoice();
        else if (Current is LoginViewModel or AccountTutorialViewModel) ShowCatalog();
        else (Current as IRefreshable)?.Refresh();
        ResumeAfterLogin(waiting); // a restricted product was waiting for this login
    }

    [RelayCommand]
    private void LogOut()
    {
        if (!IsLoggedIn) return;
        GoHome("customer logged out");
    }

    private void EndCustomerSession()
    {
        Customer = null;
        BalanceUnlocked = false;
        BalancePart = 0;
        _pinFailures = 0;
    }

    /// <summary>Asks for the account's code if needed, then runs <paramref name="then"/>.</summary>
    public void UnlockBalance(Action then)
    {
        ArgumentNullException.ThrowIfNull(then);
        if (Customer is null) return;
        if (BalanceUnlocked)
        {
            then();
            return;
        }
        if (BalanceLocked)
        {
            ShowMessage(L["Account.PinLocked"]);
            return;
        }
        Overlay = new PinPadViewModel(this, then);
    }

    internal async Task<bool> CheckPinAsync(string pin)
    {
        if (Customer is not { } c || Context.Accounts is not { } accounts) return false;
        bool ok;
        try
        {
            ok = await accounts.CheckPinAsync(c, pin).ConfigureAwait(true);
        }
#pragma warning disable CA1031 // counted as a wrong code, the customer can still pay otherwise
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Context.Log?.AccountProblem("PIN check", ex.Message);
            ok = false;
        }
        if (ok) BalanceUnlocked = true;
        else
        {
            _pinFailures++;
            Context.Log?.WrongPin(c.Id, _pinFailures);
        }
        return ok;
    }

    // Codes from the QR reader: taken on screens where the customer is just browsing.
    private void OnCodeScanned(object? sender, string code) => Ui.Post(() =>
    {
        if (!AccountsEnabled) return;
        var browsing = Current is HomeViewModel or LoginViewModel or AccountTutorialViewModel or CatalogViewModel or PaymentChoiceViewModel;
        if (!browsing || (Overlay is not null && Overlay is not MessageViewModel and not AgeCheckViewModel)) return;
        if (Overlay is MessageViewModel) CloseOverlay();
        if (Overlay is AgeCheckViewModel ageCheck) LogIn(code, ageCheck.LoginFailed);
        else if (Current is LoginViewModel login) login.Submit(code);
        else LogIn(code);
    });

    /// <summary>
    /// After a sale: takes <paramref name="debit"/> from the balance and adds <paramref name="credit"/> (change the
    /// coin changer could not give). Runs in the background; the displayed balance follows.
    /// </summary>
    internal void SettleBalance(decimal debit, decimal credit, Guid? saleId)
    {
        if (Customer is not { } customer || Context.Accounts is not { } accounts || (debit <= 0 && credit <= 0)) return;
        _ = Task.Run(async () =>
        {
            var account = customer;
            try
            {
                if (debit > 0) account = await accounts.DebitAsync(account, debit, "sale", saleId).ConfigureAwait(false);
                if (credit > 0) account = await accounts.CreditAsync(account, credit, "change not given", saleId).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // the products are already out: log it for the backoffice
            catch (Exception ex)
#pragma warning restore CA1031
            {
                Context.Log?.BalanceNotUpdated(customer.Id, debit, credit, saleId, ex.Message);
                return;
            }
            Ui.Post(() =>
            {
                if (Customer?.Id == account.Id) Customer = account;
            });
        });
    }
}
