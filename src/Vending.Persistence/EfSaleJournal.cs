using Microsoft.EntityFrameworkCore;
using Vending.Application.Dispensing;
using Vending.Application.Sales;
using Vending.Domain.Pricing;
using Vending.Domain.Sales;
using Vending.Domain.Stock;
using Vending.Hardware.Abstractions.Dispensing;
using Vending.Hardware.Abstractions.Payment;
using Vending.Persistence.Entities;

namespace Vending.Persistence;

/// <summary>
/// Sale journal on the local database. Calls are synchronous and saved before returning (a crash right after
/// must find them), serialised by a lock because dispense attempts report from several threads.
/// </summary>
public sealed class EfSaleJournal(IDbContextFactory<VendingDbContext> contexts, TimeProvider clock) : ISaleJournal, IUnfinishedSaleStore
{
    private readonly object _write = new();

    private DateTimeOffset Now => clock.GetUtcNow();

    public Guid Start(Cart cart, PaymentMethod method)
    {
        ArgumentNullException.ThrowIfNull(cart);
        var sale = new SaleEntity
        {
            Id = Guid.NewGuid(),
            StartedAt = clock.GetUtcNow(),
            Status = (int)SaleStatus.Started,
            PaymentMethod = (int)method,
            Total = cart.TotalInclVat,
        };
        foreach (var line in cart.Lines)
        {
            sale.Lines.Add(line switch
            {
                ProductLine p => new SaleLineEntity
                {
                    LineId = p.LineId, ProductId = p.Product.Id, Label = p.Product.Name.ToString(), Quantity = p.Quantity,
                    UnitPrice = p.Price.Final, RegularUnitPrice = p.Price.Regular, PriceReason = (int)p.Price.Reason, Total = p.TotalInclVat,
                },
                MenuLine m => new SaleLineEntity
                {
                    LineId = m.LineId, MenuId = m.Menu.Id, Label = m.Menu.Name.ToString(), Quantity = 1,
                    UnitPrice = m.Price, RegularUnitPrice = m.Price, PriceReason = (int)PriceReason.Regular, Total = m.Price,
                },
                _ => throw new NotSupportedException(line.GetType().Name),
            });
        }
        foreach (var unit in UnitShares.Of(cart.Lines))
            sale.Units.Add(new SaleUnitEntity { LineId = unit.LineId, ProductId = unit.Product.Id, Amount = unit.Amount, VatPercent = unit.Product.Vat.Percent });

        Write(db => db.Sales.Add(sale));
        return sale.Id;
    }

    public void Authorized(Guid saleId, CardAuthorization authorization)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        UpdateSale(saleId, s =>
        {
            s.Status = (int)SaleStatus.Authorized;
            s.AuthorizationReference = authorization.Reference;
            s.AuthorizedAmount = authorization.Amount;
        });
    }

    public void Abandoned(Guid saleId, string reason) => UpdateSale(saleId, s =>
    {
        s.Status = (int)SaleStatus.Abandoned;
        s.FinishedAt = clock.GetUtcNow();
        s.Note = Truncate(reason, 500);
    });

    public void Finished(Guid saleId, SaleStatus status, decimal charged, decimal refunded, CardCompletion? completion) => UpdateSale(saleId, s =>
    {
        s.Status = (int)status;
        s.FinishedAt = clock.GetUtcNow();
        s.Charged = charged;
        s.Refunded = refunded;
        s.TransactionId = completion?.TransactionId;
        s.CustomerReceipt = completion?.CustomerReceipt;
        s.MerchantReceipt = completion?.MerchantReceipt;
        if (completion?.Message is { } m) s.Note = Truncate(m, 500);
    });

    public IDispenseJournal Dispensing(Guid saleId) => new AttemptJournal(this, saleId);

    public void Customer(Guid saleId, int customerId, decimal balancePart) => UpdateSale(saleId, s =>
    {
        s.CustomerId = customerId;
        s.BalancePart = balancePart;
    });

    public async Task<IReadOnlyList<UnfinishedSale>> GetUnfinishedAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var open = new[] { (int)SaleStatus.Started, (int)SaleStatus.Authorized };
        var sales = await db.Sales.AsNoTracking().Include(s => s.Units).Include(s => s.Attempts)
            .Where(s => open.Contains(s.Status)).ToListAsync(cancellationToken).ConfigureAwait(false);
        return sales.OrderBy(s => s.StartedAt).Select(s => new UnfinishedSale(
            s.Id, (SaleStatus)s.Status, (PaymentMethod)s.PaymentMethod, s.Total, s.AuthorizationReference, s.AuthorizedAmount,
            s.Units.Select(u => (u.ProductId, u.Amount)).ToList(),
            s.Attempts.Select(a => new RecordedAttempt(a.ProductId, a.LeftChannelAt is not null, (DispenseOutcome?)a.Outcome)).ToList(),
            s.BalancePart))
            .ToList();
    }

    private void UpdateSale(Guid saleId, Action<SaleEntity> change) => Write(db =>
    {
        var sale = db.Sales.Single(s => s.Id == saleId);
        change(sale);
    });

    private void Write(Action<VendingDbContext> work)
    {
        lock (_write)
        {
            using var db = contexts.CreateDbContext();
            work(db);
            db.SaveChanges();
        }
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];

    private sealed class AttemptJournal(EfSaleJournal owner, Guid saleId) : IDispenseJournal
    {
        public void AttemptStarted(Guid attemptId, int productId, ChannelAddress channel) => owner.Write(db =>
        {
            var c = InventoryStore.GetOrCreate(db, channel);
            if (c.Id == 0) db.SaveChanges();
            db.DispenseAttempts.Add(new DispenseAttemptEntity
            {
                Id = attemptId, SaleId = saleId, ProductId = productId, ChannelId = c.Id, StartedAt = owner.Now,
            });
        });

        public void TokenAssigned(Guid attemptId, string token) =>
            owner.Write(db => db.DispenseAttempts.Single(a => a.Id == attemptId).Token = token);

        /// <summary>The unit fell: record it and take it out of the channel's stock in the same transaction.</summary>
        public void LeftChannel(Guid attemptId) => owner.Write(db =>
        {
            var attempt = db.DispenseAttempts.Single(a => a.Id == attemptId);
            if (attempt.LeftChannelAt is not null) return;
            attempt.LeftChannelAt = owner.Now;
            var channel = db.Channels.Include(c => c.Batches).Single(c => c.Id == attempt.ChannelId);
            var product = InventoryStore.TakeFront(channel) ?? attempt.ProductId;
            db.StockMovements.Add(new StockMovementEntity
            {
                At = attempt.LeftChannelAt.Value, ChannelId = channel.Id, ProductId = product, Delta = -1,
                Reason = StockMovementReason.Sale, SaleId = saleId, DispenseAttemptId = attemptId,
            });
        });

        public void AttemptFinished(Guid attemptId, DispenseResult result) => owner.Write(db =>
        {
            var attempt = db.DispenseAttempts.Single(a => a.Id == attemptId);
            attempt.FinishedAt = owner.Now;
            attempt.Outcome = (int)result.Outcome;
            attempt.ChannelUnusable = result.ChannelUnusable;
            attempt.Detail = result.Detail.Length <= 200 ? result.Detail : result.Detail[..200];
            if (result.ChannelUnusable && attempt.LeftChannelAt is null)
                db.Channels.Single(c => c.Id == attempt.ChannelId).IsBlocked = true;
        });
    }
}
