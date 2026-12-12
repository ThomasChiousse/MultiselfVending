using Microsoft.EntityFrameworkCore;
using Vending.Application.Accounts;

namespace Vending.Persistence.Tests;

public sealed class CustomerStoreTests : IDisposable
{
    private readonly TestDb _db = new();
    private readonly EfCustomerStore _store;

    public CustomerStoreTests() => _store = new EfCustomerStore(_db, TimeProvider.System);

    public void Dispose()
    {
        _store.Dispose();
        _db.Dispose();
    }

    private sealed class Directory : ICustomerDirectory
    {
        public Dictionary<string, RemoteCustomer> Accounts { get; } = [];
        public Dictionary<int, decimal> Balances { get; } = [];
        public bool Down { get; set; }
        public int Lookups { get; private set; }

        public Task<RemoteCustomer?> FindByCardAsync(string cardNumber, CancellationToken cancellationToken = default)
        {
            Lookups++;
            if (Down) throw new InvalidOperationException("down");
            return Task.FromResult(Accounts.GetValueOrDefault(cardNumber));
        }

        public Task SetBalanceAsync(int remoteId, decimal balance, CancellationToken cancellationToken = default)
        {
            if (Down) throw new InvalidOperationException("down");
            Balances[remoteId] = balance;
            return Task.CompletedTask;
        }
    }

    private static RemoteCustomer Remote(decimal balance = 12.50m, string? pin = "1234") =>
        new(77, "ABC123", pin, "Marie", "Durand", "m@example.com", new DateOnly(1990, 1, 2), balance);

    [Fact]
    public async Task First_login_downloads_the_account_with_its_balance_and_the_next_one_is_local()
    {
        var directory = new Directory();
        directory.Accounts["ABC123"] = Remote();
        using var accounts = new CustomerAccounts(_store, directory);

        var first = await accounts.LoginAsync(" abc123\r\n");
        Assert.Equal(LoginStatus.Success, first.Status);
        Assert.Equal(12.50m, first.Account!.Balance);
        Assert.Equal(77, first.Account.RemoteId);
        Assert.True(first.Account.HasPin);

        directory.Down = true;
        var second = await accounts.LoginAsync("ABC123");
        Assert.Equal(LoginStatus.Success, second.Status);
        Assert.Equal(first.Account.Id, second.Account!.Id);
    }

    [Fact]
    public async Task Unknown_card_and_unreachable_directory_are_told_apart()
    {
        var directory = new Directory();
        using var accounts = new CustomerAccounts(_store, directory);
        Assert.Equal(LoginStatus.UnknownCard, (await accounts.LoginAsync("NOPE")).Status);
        directory.Down = true;
        Assert.Equal(LoginStatus.DirectoryUnavailable, (await accounts.LoginAsync("NOPE")).Status);
    }

    [Fact]
    public async Task The_pin_is_checked_against_a_hash_never_stored_in_clear()
    {
        var account = await _store.AddAsync(Remote());
        Assert.True(await _store.CheckPinAsync(account.Id, "1234"));
        Assert.False(await _store.CheckPinAsync(account.Id, "0000"));
        Assert.False(await _store.CheckPinAsync(account.Id, ""));
        await using var db = _db.CreateDbContext();
        Assert.DoesNotContain("1234", (await db.Customers.SingleAsync()).PinHash!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Balance_never_goes_below_zero_and_every_movement_is_recorded()
    {
        var account = await _store.AddAsync(Remote(balance: 5m));
        var after = await _store.ChangeBalanceAsync(account.Id, -8m, "sale");
        Assert.Equal(0m, after.Balance);
        after = await _store.ChangeBalanceAsync(account.Id, 0.40m, "change not given");
        Assert.Equal(0.40m, after.Balance);

        await using var db = _db.CreateDbContext();
        var movements = await db.CustomerMovements.OrderBy(m => m.Id).ToListAsync();
        Assert.Equal([-5m, 0.40m], movements.Select(m => m.Amount));
        Assert.Equal([0m, 0.40m], movements.Select(m => m.BalanceAfter));
    }

    [Fact]
    public async Task Changed_balances_are_mirrored_to_the_directory_and_retried_when_it_was_down()
    {
        var directory = new Directory();
        directory.Accounts["ABC123"] = Remote(balance: 10m);
        using var accounts = new CustomerAccounts(_store, directory);
        var account = (await accounts.LoginAsync("ABC123")).Account!;
        Assert.Empty(await _store.UnsyncedBalancesAsync()); // just downloaded: already in sync

        directory.Down = true;
        await accounts.DebitAsync(account, 3m, "sale");
        Assert.Equal(0, await accounts.SyncAsync());
        Assert.Single(await _store.UnsyncedBalancesAsync());

        directory.Down = false;
        Assert.Equal(1, await accounts.SyncAsync());
        Assert.Equal(7m, directory.Balances[77]);
        Assert.Empty(await _store.UnsyncedBalancesAsync());
    }

    [Fact]
    public async Task An_account_not_verified_in_the_web_app_cannot_log_in_and_is_not_downloaded()
    {
        var directory = new Directory();
        directory.Accounts["ABC123"] = Remote() with { Verified = false };
        using var accounts = new CustomerAccounts(_store, directory);
        Assert.Equal(LoginStatus.NotVerified, (await accounts.LoginAsync("ABC123")).Status);
        Assert.Null(await _store.FindByCardAsync("ABC123"));
    }
}
