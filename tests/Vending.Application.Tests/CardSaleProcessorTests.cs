using Vending.Application.Dispensing;
using Vending.Application.Sales;
using Vending.Domain.Catalog;
using Vending.Domain.Common;
using Vending.Domain.Pricing;
using Vending.Domain.Sales;
using Vending.Domain.Stock;
using Vending.Hardware.Abstractions.Dispensing;
using Vending.Hardware.Abstractions.Payment;

namespace Vending.Application.Tests;

public class CardSaleProcessorTests
{
    private static readonly DateOnly Today = new(2026, 11, 30);
    private static readonly VatRate Vat = new(1, "R", 5.5m);
    private static ChannelAddress A(int tray) => new(0, tray, 0);

    private static Product P(int id, decimal price) => new()
    {
        Id = id, Name = LocalizedText.French($"P{id}"), CategoryId = 1, SalePriceInclVat = price, Vat = Vat,
    };

    private sealed class FakeTerminal : IPaymentTerminal
    {
        public PaymentOutcome AuthOutcome { get; init; } = PaymentOutcome.Approved;
        public PaymentOutcome CompleteOutcome { get; init; } = PaymentOutcome.Approved;
        public List<string> Calls { get; } = [];
        public string Name => "fake";
        public Task<TerminalStatus> GetStatusAsync(CancellationToken cancellationToken = default) => Task.FromResult(new TerminalStatus(true));
        public Task<CardAuthorization> AuthorizeAsync(decimal amount, CancellationToken cancellationToken = default)
        {
            Calls.Add($"auth {amount}");
            return Task.FromResult(new CardAuthorization(AuthOutcome, amount, "ref"));
        }
        public Task<CardCompletion> CompleteAsync(CardAuthorization authorization, decimal finalAmount, CancellationToken cancellationToken = default)
        {
            Calls.Add($"complete {finalAmount}");
            return Task.FromResult(new CardCompletion(CompleteOutcome, finalAmount));
        }
        public Task<SettlementResult> SettleAsync(CancellationToken cancellationToken = default) => Task.FromResult(new SettlementResult(true));
    }

    private sealed class Machine(params ChannelAddress[] jammed) : IDispenser
    {
        public int Requests { get; private set; }
        public Task<DispenseResult> DispenseAsync(DispenseRequest request, IDispenseObserver observer, CancellationToken cancellationToken = default)
        {
            Requests++;
            if (jammed.Contains(request.Channel)) return Task.FromResult(new DispenseResult(DispenseOutcome.NotDispensed, true, "jam"));
            observer.LeftChannel();
            return Task.FromResult(new DispenseResult(DispenseOutcome.Delivered, false, "ok"));
        }
    }

    private static Cart CartOf(params (Product P, int Q)[] items)
    {
        var cart = new Cart(new PriceCalculator([], TimeProvider.System));
        foreach (var (p, q) in items) cart.Add(p, q);
        return cart;
    }

    private static Task<CardSaleResult> Run(FakeTerminal terminal, Machine machine, Cart cart, Inventory inventory) =>
        new CardSaleProcessor(terminal, new DispenseOrchestrator(machine)).RunAsync(cart, inventory, _ => new(false), Today);

    [Fact]
    public async Task Everything_delivered_is_captured_in_full()
    {
        var terminal = new FakeTerminal();
        var result = await Run(terminal, new Machine(), CartOf((P(1, 2.50m), 2)),
            new Inventory([new ChannelStock(A(11), [new(1, 5, null)])]));

        Assert.Equal(CardSaleStatus.Completed, result.Status);
        Assert.Equal(5.00m, result.Charged);
        Assert.Equal(["auth 5.00", "complete 5.00"], terminal.Calls);
    }

    [Fact]
    public async Task Only_what_fell_is_captured()
    {
        var terminal = new FakeTerminal();
        var result = await Run(terminal, new Machine(A(12)), CartOf((P(1, 2.50m), 1), (P(2, 1.20m), 1)),
            new Inventory([new ChannelStock(A(11), [new(1, 5, null)]), new ChannelStock(A(12), [new(2, 5, null)])]));

        Assert.Equal(2.50m, result.Charged);
        Assert.Equal(1.20m, result.Refunded);
        Assert.Equal("complete 2.50", terminal.Calls[^1]);
    }

    [Fact]
    public async Task Nothing_fell_releases_with_zero()
    {
        var terminal = new FakeTerminal();
        var result = await Run(terminal, new Machine(A(11)), CartOf((P(1, 3m), 1)),
            new Inventory([new ChannelStock(A(11), [new(1, 5, null)])]));

        Assert.Equal(0m, result.Charged);
        Assert.Equal("complete 0", terminal.Calls[^1]);
    }

    [Fact]
    public async Task Unavailable_cart_is_refused_before_touching_the_terminal()
    {
        var terminal = new FakeTerminal();
        var machine = new Machine();
        var result = await Run(terminal, machine, CartOf((P(1, 3m), 3)), new Inventory([new ChannelStock(A(11), [new(1, 2, null)])]));

        Assert.Equal(CardSaleStatus.NotAvailable, result.Status);
        Assert.Equal(1, result.Missing![1]);
        Assert.Empty(terminal.Calls);
        Assert.Equal(0, machine.Requests);
    }

    [Fact]
    public async Task Declined_card_dispenses_nothing()
    {
        var machine = new Machine();
        var result = await Run(new FakeTerminal { AuthOutcome = PaymentOutcome.Declined }, machine, CartOf((P(1, 3m), 1)),
            new Inventory([new ChannelStock(A(11), [new(1, 5, null)])]));
        Assert.Equal(CardSaleStatus.PaymentNotAuthorized, result.Status);
        Assert.Equal(0, machine.Requests);
    }

    [Fact]
    public async Task Failed_capture_is_reported_for_follow_up()
    {
        var result = await Run(new FakeTerminal { CompleteOutcome = PaymentOutcome.NoResponse }, new Machine(), CartOf((P(1, 3m), 1)),
            new Inventory([new ChannelStock(A(11), [new(1, 5, null)])]));
        Assert.Equal(CardSaleStatus.CaptureFailed, result.Status);
        Assert.True(result.Dispense!.IsComplete);
    }

    [Fact]
    public async Task Balance_part_is_left_off_the_card_and_refunds_come_off_the_card_first()
    {
        var terminal = new FakeTerminal();
        var result = await new CardSaleProcessor(terminal, new DispenseOrchestrator(new Machine(A(12))))
            .RunAsync(CartOf((P(1, 2.50m), 1), (P(2, 1.20m), 1)),
                new Inventory([new ChannelStock(A(11), [new(1, 5, null)]), new ChannelStock(A(12), [new(2, 5, null)])]),
                _ => new(false), Today, customer: new SaleCustomer(7, 3.00m));

        Assert.Equal("auth 0.70", terminal.Calls[0]);
        Assert.Equal(0m, result.Charged);          // 1.20 not delivered: the card's 0.70 is released
        Assert.Equal(2.50m, result.BalanceCharged); // the balance pays the delivered 2.50 only
        Assert.NotNull(result.SaleId);
    }
}
