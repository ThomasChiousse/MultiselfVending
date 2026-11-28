using Vending.Application.Dispensing;
using Vending.Application.Sales;
using Vending.Domain.Sales;
using Vending.Hardware.Abstractions.Dispensing;
using Vending.Hardware.Abstractions.Payment;

namespace Vending.Application.Tests;

public class SaleRecoveryTests
{
    private sealed class Store(params UnfinishedSale[] sales) : IUnfinishedSaleStore
    {
        public Task<IReadOnlyList<UnfinishedSale>> GetUnfinishedAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<UnfinishedSale>>(sales);
    }

    private sealed class Journal : ISaleJournal
    {
        public List<string> Events { get; } = [];
        public Guid Start(Cart cart, PaymentMethod method) => Guid.NewGuid();
        public void Authorized(Guid saleId, CardAuthorization authorization) { }
        public void Abandoned(Guid saleId, string reason) => Events.Add("abandoned");
        public IDispenseJournal Dispensing(Guid saleId) => NullDispenseJournal.Instance;
        public void Finished(Guid saleId, SaleStatus status, decimal charged, decimal refunded, CardCompletion? completion) =>
            Events.Add($"{status} {charged} {refunded}");
    }

    private sealed class Terminal(PaymentOutcome outcome = PaymentOutcome.Approved) : IPaymentTerminal
    {
        public List<(string Reference, decimal Amount)> Completions { get; } = [];
        public string Name => "fake";
        public Task<TerminalStatus> GetStatusAsync(CancellationToken cancellationToken = default) => Task.FromResult(new TerminalStatus(true));
        public Task<CardAuthorization> AuthorizeAsync(decimal amount, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<CardCompletion> CompleteAsync(CardAuthorization authorization, decimal finalAmount, CancellationToken cancellationToken = default)
        {
            Completions.Add((authorization.Reference!, finalAmount));
            return Task.FromResult(new CardCompletion(outcome, finalAmount));
        }
        public Task<SettlementResult> SettleAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private static UnfinishedSale CardSale(SaleStatus status, params RecordedAttempt[] attempts) => new(
        Guid.NewGuid(), status, PaymentMethod.Card, Total: 5.50m, "REF-1", 5.50m,
        Units: [(1, 2.00m), (1, 2.00m), (2, 1.50m)], attempts);

    [Fact]
    public async Task Sale_interrupted_before_payment_is_abandoned()
    {
        var journal = new Journal();
        var terminal = new Terminal();
        var result = await new SaleRecovery(new Store(CardSale(SaleStatus.Started)), journal, terminal).RecoverAsync();
        Assert.Equal(SaleStatus.Abandoned, result.Single().Status);
        Assert.Empty(terminal.Completions);
    }

    [Fact]
    public async Task Crash_mid_dispense_captures_only_what_fell()
    {
        var sale = CardSale(SaleStatus.Authorized,
            new RecordedAttempt(1, LeftChannel: true, Outcome: null),                         // fell, then the PC died
            new RecordedAttempt(1, LeftChannel: false, Outcome: DispenseOutcome.NotDispensed),
            new RecordedAttempt(2, LeftChannel: false, Outcome: null));                       // in flight, never moved
        var terminal = new Terminal();
        var journal = new Journal();

        var result = (await new SaleRecovery(new Store(sale), journal, terminal).RecoverAsync()).Single();

        Assert.Equal(SaleStatus.Recovered, result.Status);
        Assert.Equal(2.00m, result.Charged);
        Assert.Equal(3.50m, result.Refunded);
        Assert.Equal(("REF-1", 2.00m), terminal.Completions.Single());
    }

    [Fact]
    public async Task Nothing_fell_releases_the_pre_authorisation()
    {
        var terminal = new Terminal();
        await new SaleRecovery(new Store(CardSale(SaleStatus.Authorized)), new Journal(), terminal).RecoverAsync();
        Assert.Equal(0m, terminal.Completions.Single().Amount);
    }

    [Fact]
    public async Task Failed_capture_on_recovery_is_flagged()
    {
        var journal = new Journal();
        var result = await new SaleRecovery(new Store(CardSale(SaleStatus.Authorized, new RecordedAttempt(2, true, DispenseOutcome.Delivered))),
            journal, new Terminal(PaymentOutcome.NoResponse)).RecoverAsync();
        Assert.Equal(SaleStatus.CaptureFailed, result.Single().Status);
        Assert.Equal("CaptureFailed 0 4.00", journal.Events.Single());
    }

    [Fact]
    public async Task Cash_sale_records_what_is_owed_without_a_terminal()
    {
        var sale = new UnfinishedSale(Guid.NewGuid(), SaleStatus.Authorized, PaymentMethod.Cash, 3m, null, 0m,
            [(7, 3m)], [new RecordedAttempt(7, false, DispenseOutcome.NotDispensed)]);
        var result = (await new SaleRecovery(new Store(sale), new Journal(), terminal: null).RecoverAsync()).Single();
        Assert.Equal(SaleStatus.Recovered, result.Status);
        Assert.Equal(3m, result.Refunded);
    }
}
