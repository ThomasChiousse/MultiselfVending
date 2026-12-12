using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Vending.Application.Accounts;

/// <summary>A customer account as this kiosk knows it. <see cref="Balance"/> is the balance in this shop.</summary>
public sealed record CustomerAccount(int Id, int? RemoteId, string CardNumber, string? FirstName, string? LastName, decimal Balance, bool HasPin)
{
    public string DisplayName => string.IsNullOrWhiteSpace(FirstName) ? CardNumber : FirstName.Trim();
}

/// <summary>An account as the central customer database (SMOCLI) holds it.</summary>
public sealed record RemoteCustomer(
    int RemoteId,
    string CardNumber,
    string? PinCode,
    string? FirstName,
    string? LastName,
    string? Email,
    DateOnly? BirthDate,
    /// <summary>Balance for this shop in SMOCLI (used only when the account comes down for the first time).</summary>
    decimal Balance,
    /// <summary>Account checked in the web app (age verification). Unchecked accounts cannot log in.</summary>
    bool Verified = true);

/// <summary>A balance that changed here and is not yet mirrored to the central database.</summary>
public sealed record UnsyncedBalance(int CustomerId, int RemoteId, decimal Balance);

/// <summary>Customer accounts in the kiosk's own database: the reference for this shop's balance.</summary>
public interface ICustomerStore
{
    Task<CustomerAccount?> FindByCardAsync(string cardNumber, CancellationToken cancellationToken = default);

    /// <summary>First login here: the account comes down from the central database with its balance for this shop.</summary>
    Task<CustomerAccount> AddAsync(RemoteCustomer remote, CancellationToken cancellationToken = default);

    /// <summary>Name, e-mail, PIN… changed in the web app (never the balance: this kiosk is the reference).</summary>
    Task UpdateProfileAsync(int customerId, RemoteCustomer remote, CancellationToken cancellationToken = default);

    Task<bool> CheckPinAsync(int customerId, string pin, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds <paramref name="delta"/> (negative = debit) and records the movement; the balance never goes below 0.
    /// Returns the new account. <paramref name="saleId"/> links the movement to a sale (also recorded on the sale).
    /// </summary>
    Task<CustomerAccount> ChangeBalanceAsync(int customerId, decimal delta, string reason, Guid? saleId = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<UnsyncedBalance>> UnsyncedBalancesAsync(CancellationToken cancellationToken = default);

    /// <summary>The central database now holds <paramref name="balance"/> (ignored if the balance changed meanwhile).</summary>
    Task MarkSyncedAsync(int customerId, decimal balance, CancellationToken cancellationToken = default);
}

/// <summary>The central customer database (SMOCLI): accounts created in the web app, balances of every shop.</summary>
public interface ICustomerDirectory
{
    /// <summary>Null when no account has this card number.</summary>
    Task<RemoteCustomer?> FindByCardAsync(string cardNumber, CancellationToken cancellationToken = default);

    /// <summary>Sets the customer's balance for this shop (creates the row if needed).</summary>
    Task SetBalanceAsync(int remoteId, decimal balance, CancellationToken cancellationToken = default);
}

public enum LoginStatus
{
    Success,
    /// <summary>No account with this number, here or in the central database.</summary>
    UnknownCard,
    /// <summary>Not known here and the central database could not be reached: try again later.</summary>
    DirectoryUnavailable,
    /// <summary>The account exists but has not been verified yet in the web app (CLIENT.VERIFIER).</summary>
    NotVerified,
}

public sealed record LoginResult(LoginStatus Status, CustomerAccount? Account = null);

/// <summary>
/// Customer accounts: login with the card number (QR code), balance debits/credits, and the mirror of each
/// balance in the central database. This kiosk's database is the reference; the central copy is updated after
/// every change and again periodically until it succeeds (the kiosk works offline).
/// </summary>
public sealed partial class CustomerAccounts : IDisposable
{
    private readonly ICustomerStore _store;
    private readonly ICustomerDirectory? _directory;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _sync = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private Task? _loop;

    public CustomerAccounts(ICustomerStore store, ICustomerDirectory? directory, ILogger<CustomerAccounts>? logger = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _directory = directory;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public static string NormalizeCard(string cardNumber) => (cardNumber ?? "").Trim().ToUpperInvariant();

    public async Task<LoginResult> LoginAsync(string cardNumber, CancellationToken cancellationToken = default)
    {
        var card = NormalizeCard(cardNumber);
        if (card.Length == 0) return new LoginResult(LoginStatus.UnknownCard);

        var local = await _store.FindByCardAsync(card, cancellationToken).ConfigureAwait(false);
        if (local is not null)
        {
            LogLogin(local.Id, local.Balance, "local");
            if (_directory is not null && local.RemoteId is not null) _ = RefreshProfileAsync(local, card);
            return new LoginResult(LoginStatus.Success, local);
        }

        if (_directory is null) return new LoginResult(LoginStatus.UnknownCard);
        RemoteCustomer? remote;
        try
        {
            remote = await _directory.FindByCardAsync(card, cancellationToken).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // the central database being down must not break the kiosk
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogDirectoryFailed("login", ex);
            return new LoginResult(LoginStatus.DirectoryUnavailable);
        }
        if (remote is null)
        {
            LogUnknownCard(card);
            return new LoginResult(LoginStatus.UnknownCard);
        }
        if (!remote.Verified)
        {
            LogNotVerified(remote.RemoteId);
            return new LoginResult(LoginStatus.NotVerified);
        }
        var added = await _store.AddAsync(remote with { CardNumber = card }, cancellationToken).ConfigureAwait(false);
        LogLogin(added.Id, added.Balance, "first login, downloaded");
        return new LoginResult(LoginStatus.Success, added);
    }

    public Task<bool> CheckPinAsync(CustomerAccount account, string pin, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(account);
        return _store.CheckPinAsync(account.Id, (pin ?? "").Trim(), cancellationToken);
    }

    /// <summary>Takes <paramref name="amount"/> from the balance (at most the balance). Returns the updated account.</summary>
    public Task<CustomerAccount> DebitAsync(CustomerAccount account, decimal amount, string reason, Guid? saleId = null) =>
        ChangeAsync(account, -amount, reason, saleId);

    public Task<CustomerAccount> CreditAsync(CustomerAccount account, decimal amount, string reason, Guid? saleId = null) =>
        ChangeAsync(account, amount, reason, saleId);

    private async Task<CustomerAccount> ChangeAsync(CustomerAccount account, decimal delta, string reason, Guid? saleId)
    {
        ArgumentNullException.ThrowIfNull(account);
        if (delta == 0) return account;
        var updated = await _store.ChangeBalanceAsync(account.Id, delta, reason, saleId).ConfigureAwait(false);
        LogBalanceChanged(account.Id, delta, updated.Balance, reason);
        _ = SyncAsync(); // mirror now; the periodic sync retries if the central database is unreachable
        return updated;
    }

    /// <summary>Starts the periodic mirror of balances to the central database.</summary>
    public void Start(TimeSpan interval)
    {
        if (_directory is null || _loop is not null) return;
        _loop = Task.Run(async () =>
        {
            while (!_stop.IsCancellationRequested)
            {
                await SyncAsync(_stop.Token).ConfigureAwait(false);
                try { await Task.Delay(interval, _stop.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
            }
        });
    }

    /// <summary>Sends every balance not yet mirrored. Returns how many were sent.</summary>
    public async Task<int> SyncAsync(CancellationToken cancellationToken = default)
    {
        if (_directory is null) return 0;
        await _sync.WaitAsync(cancellationToken).ConfigureAwait(false);
        var sent = 0;
        try
        {
            foreach (var pending in await _store.UnsyncedBalancesAsync(cancellationToken).ConfigureAwait(false))
            {
                await _directory.SetBalanceAsync(pending.RemoteId, pending.Balance, cancellationToken).ConfigureAwait(false);
                await _store.MarkSyncedAsync(pending.CustomerId, pending.Balance, cancellationToken).ConfigureAwait(false);
                LogMirrored(pending.CustomerId, pending.Balance);
                sent++;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
#pragma warning disable CA1031 // retried at the next sync
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogDirectoryFailed("balance sync", ex);
        }
        finally
        {
            _sync.Release();
        }
        return sent;
    }

    private async Task RefreshProfileAsync(CustomerAccount local, string card)
    {
        try
        {
            if (await _directory!.FindByCardAsync(card).ConfigureAwait(false) is { } remote)
                await _store.UpdateProfileAsync(local.Id, remote, CancellationToken.None).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // best effort: the local profile stays as it was
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogDirectoryFailed("profile refresh", ex);
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
        _sync.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Customer #{CustomerId} logged in ({How}), balance {Balance} €")]
    private partial void LogLogin(int customerId, decimal balance, string how);

    [LoggerMessage(Level = LogLevel.Information, Message = "Customer account {RemoteId} not verified yet: login refused")]
    private partial void LogNotVerified(int remoteId);

    [LoggerMessage(Level = LogLevel.Information, Message = "No customer account with card number {Card}")]
    private partial void LogUnknownCard(string card);

    [LoggerMessage(Level = LogLevel.Information, Message = "Customer #{CustomerId} balance {Delta:+0.00;-0.00} € ({Reason}) → {Balance} €")]
    private partial void LogBalanceChanged(int customerId, decimal delta, decimal balance, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Customer #{CustomerId} balance {Balance} € mirrored to the central database")]
    private partial void LogMirrored(int customerId, decimal balance);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Central customer database unavailable ({What})")]
    private partial void LogDirectoryFailed(string what, Exception ex);
}
