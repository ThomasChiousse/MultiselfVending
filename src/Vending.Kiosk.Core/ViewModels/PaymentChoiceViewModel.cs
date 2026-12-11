using CommunityToolkit.Mvvm.Input;
using Vending.Application.Sales;
using Vending.Domain.Sales;

namespace Vending.Kiosk.Core.ViewModels;

/// <summary>Order recap, payment means, and "would you like a ticket?".</summary>
public sealed partial class PaymentChoiceViewModel : ScreenViewModel
{
    private readonly ShellViewModel _shell;

    public PaymentChoiceViewModel(ShellViewModel shell, IReadOnlyList<PaymentMethod> methods) : base(shell.L)
    {
        _shell = shell;
        CardAvailable = methods.Contains(PaymentMethod.Card);
        CashAvailable = methods.Contains(PaymentMethod.Cash);
        shell.PropertyChanged += OnShellChanged;
    }

    public bool CardAvailable { get; }
    public bool CashAvailable { get; }
    public string TotalText => L.Money(Total);
    private decimal Total => _shell.Cart?.TotalInclVat ?? 0;

    // ---- customer balance ------------------------------------------------------------------------------

    private decimal Balance => _shell.Customer?.Balance ?? 0;

    /// <summary>A logged-in customer with something on their balance (and not locked out by wrong codes).</summary>
    public bool CanUseBalance => _shell.IsLoggedIn && _shell.Context.AccountSales is not null && Balance > 0 && !_shell.BalanceLocked;

    /// <summary>The balance pays the whole order: "Payer avec mon solde".</summary>
    public bool BalanceCoversAll => CanUseBalance && Balance >= Total;

    /// <summary>The balance pays part of it: "Utiliser mon solde", the rest by card / cash.</summary>
    public bool CanUsePartOfBalance => CanUseBalance && !BalanceCoversAll && !UsingBalance;

    public bool UsingBalance => _shell.BalancePart > 0;
    public string BalanceText => L.Format("Payment.YourBalance", L.Money(Balance));
    public string? BalanceUsedText => UsingBalance ? L.Format("Payment.BalanceUsed", L.Money(_shell.BalancePart)) : null;
    public string? LeftToPayText => UsingBalance ? L.Format("Payment.LeftToPay", L.Money(Total - _shell.BalancePart)) : null;

    [RelayCommand]
    private void PayWithBalance() => _shell.UnlockBalance(() =>
    {
        _shell.BalancePart = Total;
        _shell.StartSale(PaymentMethod.Account);
    });

    [RelayCommand]
    private void UseBalance() => _shell.UnlockBalance(() =>
    {
        _shell.BalancePart = Math.Min(Balance, Total);
        RefreshBalance();
    });

    [RelayCommand]
    private void StopUsingBalance()
    {
        _shell.BalancePart = 0;
        RefreshBalance();
    }

    private void RefreshBalance()
    {
        foreach (var name in new[] { nameof(CanUseBalance), nameof(BalanceCoversAll), nameof(CanUsePartOfBalance), nameof(UsingBalance),
                     nameof(BalanceText), nameof(BalanceUsedText), nameof(LeftToPayText) })
            OnPropertyChanged(name);
    }

    public IReadOnlyList<RecapLineViewModel> Lines => _shell.Cart?.Lines.Select(line => line switch
    {
        ProductLine p => new RecapLineViewModel(p.Product.Name.Get(L.CatalogLanguage), null,
            $"{p.Quantity} × {L.Money(p.Price.Final)}", L.Money(p.TotalInclVat),
            p.Product.ImagePaths.Count > 0 ? p.Product.ImagePaths[0] : null, false),
        MenuLine m => new RecapLineViewModel(m.Menu.Name.Get(L.CatalogLanguage),
            string.Join(", ", m.Choices.Select(c => c.Product.Name.Get(L.CatalogLanguage))),
            $"1 × {L.Money(m.Price)}", L.Money(m.TotalInclVat), m.Menu.ImagePath, true),
        _ => throw new NotSupportedException(),
    }).ToList() ?? [];

    /// <summary>The ticket question only makes sense when a printer is installed.</summary>
    public bool AsksForReceipt => _shell.Context.Options.Receipt.PrinterInstalled;
    public bool WantsReceipt => _shell.WantsReceipt;

    [RelayCommand] private void ReceiptYes() => _shell.WantsReceipt = true;
    [RelayCommand] private void ReceiptNo() => _shell.WantsReceipt = false;

    [RelayCommand] private void PayByCard() => _shell.StartSale(PaymentMethod.Card);
    [RelayCommand] private void PayByCash() => _shell.StartSale(PaymentMethod.Cash);
    [RelayCommand] private void Back() => _shell.ShowCatalog();

    private void OnShellChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.WantsReceipt)) OnPropertyChanged(nameof(WantsReceipt));
        if (e.PropertyName == nameof(ShellViewModel.Customer)) RefreshBalance();
    }

    public override void Dispose()
    {
        _shell.PropertyChanged -= OnShellChanged;
        base.Dispose();
    }
}
