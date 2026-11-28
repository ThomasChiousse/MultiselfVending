using Microsoft.EntityFrameworkCore;
using Vending.Application.Dispensing;
using Vending.Application.Sales;
using Vending.Domain.Catalog;
using Vending.Domain.Pricing;
using Vending.Domain.Sales;
using Vending.Domain.Stock;
using Vending.Hardware.Abstractions.Dispensing;
using Vending.Hardware.Abstractions.Payment;
using Vending.Persistence.Entities;

namespace Vending.Persistence.Tests;

public sealed class PersistenceTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 11, 30);
    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    private void Seed()
    {
        using var db = _db.CreateDbContext();
        db.VatRates.AddRange(new VatRateEntity { Id = 1, Code = "REDUIT", Percent = 5.5m }, new VatRateEntity { Id = 3, Code = "NORMAL", Percent = 20m });
        db.Categories.Add(new CategoryEntity { Id = 1, Name = new Translations { ["fr"] = "Boissons", ["en"] = "Drinks" } });
        db.Products.AddRange(
            new ProductEntity { Id = 10, CategoryId = 1, Name = new Translations { ["fr"] = "Eau" }, SalePriceInclVat = 1.00m, VatRateId = 1,
                DiscountKind = DiscountKindEntity.Percent, DiscountValue = 10, RecreditAmount = 0.05m, ImagePaths = ["eau.png"],
                Associations = [new ProductAssociationEntity { AssociatedProductId = 11, SortOrder = 0 }] },
            new ProductEntity { Id = 11, CategoryId = 1, Name = new Translations { ["fr"] = "Red Bull" }, SalePriceInclVat = 2.50m, VatRateId = 3,
                IsHeavyOrFragile = true, DispenseSpeed = 5, PostDispenseTenths = 3, MinimumAge = 16 });
        db.SaveChanges();
        db.GlobalRecommendations.Add(new GlobalRecommendationEntity { ProductId = 11 });
        db.Menus.Add(new MenuEntity
        {
            Id = 1, Name = new Translations { ["fr"] = "Formule" }, PriceInclVat = 3.00m,
            Steps = [new MenuStepEntity { Id = 1, Name = new Translations { ["fr"] = "Boisson" }, Options =
                [new MenuOptionEntity { ProductId = 10 }, new MenuOptionEntity { ProductId = 11, Supplement = 0.50m }] }],
        });
        db.HappyHours.Add(new HappyHourEntity
        {
            Id = 1, Name = "Midi", Percent = 20, DaysMask = CatalogStore.DaysToMask([DayOfWeek.Monday, DayOfWeek.Friday]),
            Start = new TimeOnly(11, 30), End = new TimeOnly(14, 0), Products = [new HappyHourProductEntity { ProductId = 10 }],
        });
        db.Channels.Add(new ChannelEntity
        {
            Machine = 0, Tray = 11, Channel = 0, Capacity = 10,
            Batches = [new StockBatchEntity { Position = 0, ProductId = 10, Quantity = 2, ExpiresOn = Today.AddDays(3) },
                       new StockBatchEntity { Position = 1, ProductId = 11, Quantity = 4 }],
        });
        db.SaveChanges();
    }

    [Fact]
    public async Task Catalogue_round_trips_into_domain_objects()
    {
        Seed();
        var catalog = await new CatalogStore(_db).LoadAsync();

        var water = catalog.Products[10];
        Assert.Equal("Eau", water.Name.Get("fr"));
        Assert.Equal(0.90m, water.Discount!.ApplyTo(water.SalePriceInclVat));
        Assert.Equal([11], water.AssociatedProductIds);
        Assert.Equal(5.5m, water.Vat.Percent);
        Assert.Equal(["eau.png"], water.ImagePaths);

        var redBull = catalog.Products[11];
        Assert.True(redBull.IsHeavyOrFragile);
        Assert.Equal(new DispenseSettings(5, 3), redBull.DispenseOverride);
        Assert.Equal(16, redBull.MinimumAge);

        Assert.Equal("Drinks", catalog.Categories.Single().Name.Get("en"));
        Assert.Equal(0.50m, catalog.Menus.Single().Steps.Single().Options.Single(o => o.ProductId == 11).Supplement);
        Assert.Equal(new HashSet<DayOfWeek> { DayOfWeek.Monday, DayOfWeek.Friday }, catalog.HappyHours.Single().Days);
        Assert.Equal([11], catalog.GlobalRecommendations);
    }

    [Fact]
    public async Task Inventory_keeps_batch_order_and_refill_goes_behind()
    {
        Seed();
        var store = new InventoryStore(_db, TimeProvider.System);
        await store.LoadAtBackAsync(new ChannelAddress(0, 11, 0), new StockBatch(10, 3, Today.AddDays(9)));

        var channel = (await store.LoadAsync())[new ChannelAddress(0, 11, 0)];
        Assert.Equal([10, 11, 10], channel.Batches.Select(b => b.ProductId));
        Assert.Equal(10, channel.SellableProduct(Today));

        await using var db = _db.CreateDbContext();
        Assert.Equal(3, db.StockMovements.Single(m => m.Reason == StockMovementReason.Refill).Delta);
    }

    private sealed class Terminal : IPaymentTerminal
    {
        public List<decimal> Completions { get; } = [];
        public string Name => "fake";
        public Task<TerminalStatus> GetStatusAsync(CancellationToken cancellationToken = default) => Task.FromResult(new TerminalStatus(true));
        public Task<CardAuthorization> AuthorizeAsync(decimal amount, CancellationToken cancellationToken = default) =>
            Task.FromResult(new CardAuthorization(PaymentOutcome.Approved, amount, "AUTH-42"));
        public Task<CardCompletion> CompleteAsync(CardAuthorization authorization, decimal finalAmount, CancellationToken cancellationToken = default)
        {
            Completions.Add(finalAmount);
            return Task.FromResult(new CardCompletion(PaymentOutcome.Approved, finalAmount, "TX-1", "ticket"));
        }
        public Task<SettlementResult> SettleAsync(CancellationToken cancellationToken = default) => Task.FromResult(new SettlementResult(true));
    }

    private sealed class Machine : IDispenser
    {
        public Task<DispenseResult> DispenseAsync(DispenseRequest request, IDispenseObserver observer, CancellationToken cancellationToken = default)
        {
            observer.TokenAssigned("AB123");
            observer.LeftChannel();
            return Task.FromResult(new DispenseResult(DispenseOutcome.Delivered, false, "Collected"));
        }
    }

    [Fact]
    public async Task Card_sale_is_journaled_and_stock_decremented_in_the_database()
    {
        Seed();
        var catalog = await new CatalogStore(_db).LoadAsync();
        var inventory = await new InventoryStore(_db, TimeProvider.System).LoadAsync();
        var cart = new Cart(new PriceCalculator(catalog.HappyHours, TimeProvider.System));
        cart.Add(catalog.Products[10], 2);
        cart.Add(catalog.Products[11]); // reachable once both waters are out
        var journal = new EfSaleJournal(_db, TimeProvider.System);

        var result = await new CardSaleProcessor(new Terminal(), new DispenseOrchestrator(new Machine()))
            .RunAsync(cart, inventory, id => new(catalog.Products[id].IsHeavyOrFragile), Today, journal);

        Assert.Equal(CardSaleStatus.Completed, result.Status);
        await using var db = _db.CreateDbContext();
        var sale = await db.Sales.Include(s => s.Lines).Include(s => s.Units).Include(s => s.Attempts).SingleAsync();
        Assert.Equal((int)SaleStatus.Completed, sale.Status);
        Assert.Equal("AUTH-42", sale.AuthorizationReference);
        Assert.Equal("TX-1", sale.TransactionId);
        Assert.Equal(3, sale.Units.Count);
        Assert.Equal(sale.Total, sale.Units.Sum(u => u.Amount));
        Assert.All(sale.Attempts, a => Assert.Equal("AB123", a.Token));
        Assert.All(sale.Attempts, a => Assert.NotNull(a.LeftChannelAt));

        var batches = await db.StockBatches.OrderBy(b => b.Position).ToListAsync();
        Assert.Equal(11, batches.Single().ProductId);
        Assert.Equal(3, batches.Single().Quantity);
        Assert.Equal(-3, await db.StockMovements.Where(m => m.Reason == StockMovementReason.Sale).SumAsync(m => m.Delta));
        Assert.Empty(await journal.GetUnfinishedAsync());
    }

    [Fact]
    public async Task Sale_cut_by_a_crash_is_found_and_recovered()
    {
        Seed();
        var catalog = await new CatalogStore(_db).LoadAsync();
        var cart = new Cart(new PriceCalculator([], TimeProvider.System));
        cart.Add(catalog.Products[11]);
        cart.Add(catalog.Products[11]);
        var journal = new EfSaleJournal(_db, TimeProvider.System);

        // What the kiosk had written when the power went off: authorised, one unit fell, one in flight.
        var saleId = journal.Start(cart, PaymentMethod.Card);
        journal.Authorized(saleId, new CardAuthorization(PaymentOutcome.Approved, 5.00m, "AUTH-9"));
        var attempts = journal.Dispensing(saleId);
        var first = Guid.NewGuid();
        attempts.AttemptStarted(first, 11, new ChannelAddress(0, 11, 0));
        attempts.LeftChannel(first);
        attempts.AttemptStarted(Guid.NewGuid(), 11, new ChannelAddress(0, 11, 0));

        var terminal = new Terminal();
        var recovered = await new SaleRecovery(journal, journal, terminal).RecoverAsync();

        Assert.Equal(2.50m, recovered.Single().Charged);
        Assert.Equal([2.50m], terminal.Completions);
        await using var db = _db.CreateDbContext();
        Assert.Equal((int)SaleStatus.Recovered, (await db.Sales.SingleAsync()).Status);
        Assert.Empty(await journal.GetUnfinishedAsync());
    }

    [Fact]
    public async Task Failed_channel_is_persisted_as_blocked()
    {
        Seed();
        var journal = new EfSaleJournal(_db, TimeProvider.System);
        var cart = new Cart(new PriceCalculator([], TimeProvider.System));
        cart.Add((await new CatalogStore(_db).LoadAsync()).Products[10]);
        var saleId = journal.Start(cart, PaymentMethod.Card);
        var attempts = journal.Dispensing(saleId);
        var id = Guid.NewGuid();
        attempts.AttemptStarted(id, 10, new ChannelAddress(0, 11, 0));
        attempts.AttemptFinished(id, new DispenseResult(DispenseOutcome.NotDispensed, true, "motor"));

        var inventory = await new InventoryStore(_db, TimeProvider.System).LoadAsync();
        Assert.True(inventory[new ChannelAddress(0, 11, 0)].IsBlocked);
    }
}
