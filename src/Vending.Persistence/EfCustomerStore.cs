using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Vending.Application.Accounts;
using Vending.Persistence.Entities;

namespace Vending.Persistence;

/// <summary>Customer accounts and their balance in this shop, in the local database.</summary>
public sealed class EfCustomerStore(IDbContextFactory<VendingDbContext> contexts, TimeProvider clock) : ICustomerStore, IDisposable
{
    private readonly SemaphoreSlim _balance = new(1, 1);

    public async Task<CustomerAccount?> FindByCardAsync(string cardNumber, CancellationToken cancellationToken = default)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var c = await db.Customers.SingleOrDefaultAsync(x => x.CardNumber == cardNumber, cancellationToken).ConfigureAwait(false);
        if (c is null) return null;
        c.LastVisitAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ToAccount(c);
    }

    public async Task<CustomerAccount> AddAsync(RemoteCustomer remote, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(remote);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var now = clock.GetUtcNow();
        var c = new CustomerEntity
        {
            RemoteId = remote.RemoteId,
            CardNumber = remote.CardNumber,
            Balance = Math.Max(0, remote.Balance),
            SyncedBalance = remote.Balance,
            CreatedAt = now,
            LastVisitAt = now,
        };
        CopyProfile(c, remote);
        db.Customers.Add(c);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ToAccount(c);
    }

    public async Task UpdateProfileAsync(int customerId, RemoteCustomer remote, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(remote);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var c = await db.Customers.SingleAsync(x => x.Id == customerId, cancellationToken).ConfigureAwait(false);
        CopyProfile(c, remote);
        c.RemoteId = remote.RemoteId;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> CheckPinAsync(int customerId, string pin, CancellationToken cancellationToken = default)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var c = await db.Customers.AsNoTracking().SingleAsync(x => x.Id == customerId, cancellationToken).ConfigureAwait(false);
        return c.PinHash is null || (pin.Length > 0 && string.Equals(c.PinHash, Hash(c.CardNumber, pin), StringComparison.Ordinal));
    }

    public async Task<CustomerAccount> ChangeBalanceAsync(int customerId, decimal delta, string reason, Guid? saleId = null,
        CancellationToken cancellationToken = default)
    {
        await _balance.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // One SaveChanges writes balance, movement and sale together (atomic on its own). No explicit transaction:
            // SQL Server's retrying execution strategy refuses user-initiated ones. The semaphore keeps the
            // read-modify-write of the balance to one at a time in this kiosk.
            await using var db = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            var c = await db.Customers.SingleAsync(x => x.Id == customerId, cancellationToken).ConfigureAwait(false);
            var applied = Math.Max(delta, -c.Balance); // never below 0
            c.Balance += applied;
            db.CustomerMovements.Add(new CustomerMovementEntity
            {
                CustomerId = customerId, At = clock.GetUtcNow(), Amount = applied, BalanceAfter = c.Balance,
                Reason = reason.Length <= 200 ? reason : reason[..200], SaleId = saleId,
            });
            if (saleId is { } id && applied < 0 && await db.Sales.SingleOrDefaultAsync(s => s.Id == id, cancellationToken).ConfigureAwait(false) is { } sale)
            {
                sale.CustomerId = customerId;
                sale.BalanceCharged += -applied;
            }
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return ToAccount(c);
        }
        finally
        {
            _balance.Release();
        }
    }

    public async Task<IReadOnlyList<UnsyncedBalance>> UnsyncedBalancesAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return await db.Customers.AsNoTracking()
            .Where(c => c.RemoteId != null && (c.SyncedBalance == null || c.SyncedBalance != c.Balance))
            .OrderBy(c => c.Id)
            .Select(c => new UnsyncedBalance(c.Id, c.RemoteId!.Value, c.Balance))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task MarkSyncedAsync(int customerId, decimal balance, CancellationToken cancellationToken = default)
    {
        await _balance.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var db = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            var c = await db.Customers.SingleAsync(x => x.Id == customerId, cancellationToken).ConfigureAwait(false);
            c.SyncedBalance = balance; // if the balance moved meanwhile, it stays different and goes at the next sync
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _balance.Release();
        }
    }

    public void Dispose() => _balance.Dispose();

    private static void CopyProfile(CustomerEntity c, RemoteCustomer remote)
    {
        c.FirstName = Cut(remote.FirstName, 100);
        c.LastName = Cut(remote.LastName, 100);
        c.Email = Cut(remote.Email, 200);
        c.BirthDate = remote.BirthDate;
        c.PinHash = string.IsNullOrWhiteSpace(remote.PinCode) ? null : Hash(c.CardNumber, remote.PinCode.Trim());
    }

    private static string? Cut(string? s, int max) => s is null ? null : s.Length <= max ? s.Trim() : s[..max].Trim();

    /// <summary>The code is never stored in clear here: salted with the card number.</summary>
    internal static string Hash(string cardNumber, string pin) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(cardNumber + ":" + pin)));

    private static CustomerAccount ToAccount(CustomerEntity c) =>
        new(c.Id, c.RemoteId, c.CardNumber, c.FirstName, c.LastName, c.Balance, c.PinHash is not null);
}
