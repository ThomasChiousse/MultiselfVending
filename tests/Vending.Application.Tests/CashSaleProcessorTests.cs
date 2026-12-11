using Vending.Application.Dispensing;
using Vending.Application.Sales;
using Vending.Domain.Catalog;
using Vending.Domain.Common;
using Vending.Domain.Pricing;
using Vending.Domain.Sales;
using Vending.Domain.Stock;
using Vending.Hardware.Abstractions.Cash;
using Vending.Hardware.Abstractions.Dispensing;

namespace Vending.Application.Tests;

public class CashSaleProcessorTests
{
    private static readonly DateOnly Today = new(2026, 11, 30);
    private static readonly ChannelAddress Ok = new(0, 11, 0);
    private static readonly ChannelAddress Jam = new(0, 12, 0);

    private sealed class Changer : ICoinChanger
    {
        public bool Accepting { get; private set; }
        public List<decimal> Paid { get; } = [];
        public bool IsReady => true;
        public decimal ChangeStep => 0.05m;
        public event EventHandler<CoinInserted>? CoinInserted;
        public event EventHandler<decimal>? CoinDispensed { add { } remove { } }
        public event EventHandler<CoinChangerFault>? Fault { add { } remove { } }
        public event EventHandler? ReturnLeverPressed { add { } remove { } }
        public void Insert(decimal v) { if (Accepting) CoinInserted?.Invoke(this, new(v, CoinDestination.Tubes)); }
        public Task OpenAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void StartAccepting() => Accepting = true;
        public void StopAccepting() => Accepting = false;
        public decimal EstimateShortfall(decimal amount) => 0;
        public Task<decimal> DispenseAsync(decimal amount, CancellationToken cancellationToken = default) { Paid.Add(amount); return Task.FromResult(amount); }
        public IReadOnlyList<TubeLevel> GetTubeLevels() => [];
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class Machine : IDispenser
    {
        public Task<DispenseResult> DispenseAsync(DispenseRequest request, IDispenseObserver observer, CancellationToken cancellationToken = default)
        {
            if (request.Channel == Jam) return Task.FromResult(new DispenseResult(DispenseOutcome.NotDispensed, true, "jam"));
            observer.LeftChannel();
            return Task.FromResult(new DispenseResult(DispenseOutcome.Delivered, false, "ok"));
        }
    }

    private static readonly VatRate Vat = new(1, "R", 5.5m);
    private static Product P(int id, decimal price) => new() { Id = id, Name = LocalizedText.French("p"), CategoryId = 1, SalePriceInclVat = price, Vat = Vat };

    private static (CashSaleProcessor, Changer, Cart, Inventory) Setup()
    {
        var changer = new Changer();
        var cart = new Cart(new PriceCalculator([], TimeProvider.System));
        cart.Add(P(1, 1.50m));
        cart.Add(P(2, 0.80m));
        var inventory = new Inventory([new ChannelStock(Ok, [new(1, 3, null)]), new ChannelStock(Jam, [new(2, 3, null)])]);
        return (new CashSaleProcessor(changer, new DispenseOrchestrator(new Machine())), changer, cart, inventory);
    }

    [Fact]
    public async Task Change_plus_value_of_undispensed_items_is_given_back()
    {
        var (processor, changer, cart, inventory) = Setup();
        var sale = processor.Start(cart, inventory, _ => new(false), Today, out _)!;
        changer.Insert(2m);
        changer.Insert(0.50m);

        var result = await sale.Result;
        Assert.Equal(CashSaleStatus.Completed, result.Status);
        Assert.Equal(1.50m, result.Charged);
        Assert.Equal([1.00m], changer.Paid); // 0.20 overpaid + 0.80 for the jammed product
    }

    [Fact]
    public async Task Cancel_before_paying_returns_the_coins()
    {
        var (processor, changer, cart, inventory) = Setup();
        var sale = processor.Start(cart, inventory, _ => new(false), Today, out _)!;
        changer.Insert(1m);

        var result = await sale.CancelAsync();
        Assert.Equal(CashSaleStatus.Cancelled, result.Status);
        Assert.Equal([1m], changer.Paid);
        Assert.False(changer.Accepting);
    }

    [Fact]
    public void Unavailable_cart_never_opens_the_changer()
    {
        var (processor, changer, cart, _) = Setup();
        var sale = processor.Start(cart, new Inventory([]), _ => new(false), Today, out var notAvailable);
        Assert.Null(sale);
        Assert.Equal(CashSaleStatus.NotAvailable, notAvailable!.Status);
        Assert.False(changer.Accepting);
    }

    [Fact]
    public async Task Balance_part_lowers_the_cash_due_and_refunds_go_back_in_cash_first()
    {
        var (processor, changer, cart, inventory) = Setup(); // 1.50 delivered + 0.80 jammed
        var sale = processor.Start(cart, inventory, _ => new(false), Today, out _, customer: new SaleCustomer(7, 2.00m))!;
        Assert.Equal(0.30m, sale.Session.AmountDue);
        changer.Insert(0.50m);

        var result = await sale.Result;
        Assert.Equal(0m, result.Charged);
        Assert.Equal(1.50m, result.BalanceCharged);
        Assert.Equal([0.50m], changer.Paid); // 0.20 overpaid + the 0.30 cash part of the refund
    }

    [Fact]
    public async Task Account_sale_charges_the_balance_only_for_what_was_delivered()
    {
        var (_, _, cart, inventory) = Setup();
        var result = await new AccountSaleProcessor(new DispenseOrchestrator(new Machine()))
            .RunAsync(cart, inventory, _ => new(false), Today, new SaleCustomer(7, 10m));
        Assert.Equal(AccountSaleStatus.Completed, result.Status);
        Assert.Equal(1.50m, result.Charged);
        Assert.Equal(0.80m, result.Refunded);
    }
}
