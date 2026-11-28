using Vending.Application.Payments;
using Vending.Hardware.Abstractions.Cash;

namespace Vending.Application.Tests;

public class CashPaymentSessionTests
{
    private sealed class FakeChanger : ICoinChanger
    {
        public decimal TubeTotal { get; set; } = 50m;
        public bool Accepting { get; private set; }
        public List<decimal> Dispensed { get; } = [];
        public bool IsReady => true;
        public decimal ChangeStep => 0.05m;

        public event EventHandler<CoinInserted>? CoinInserted;
        public event EventHandler<decimal>? CoinDispensed;
        public event EventHandler<CoinChangerFault>? Fault { add { } remove { } }
        public event EventHandler? ReturnLeverPressed { add { } remove { } }

        public void Insert(decimal value) { if (Accepting) CoinInserted?.Invoke(this, new(value, CoinDestination.Tubes)); }
        public Task OpenAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void StartAccepting() => Accepting = true;
        public void StopAccepting() => Accepting = false;
        public decimal EstimateShortfall(decimal amount) => Math.Max(0, amount - TubeTotal);
        public Task<decimal> DispenseAsync(decimal amount, CancellationToken cancellationToken = default)
        {
            var paid = Math.Min(amount, TubeTotal);
            TubeTotal -= paid;
            Dispensed.Add(paid);
            CoinDispensed?.Invoke(this, paid);
            return Task.FromResult(paid);
        }
        public IReadOnlyList<TubeLevel> GetTubeLevels() => [];
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Exact_payment_completes_and_stops_accepting()
    {
        var changer = new FakeChanger();
        using var session = new CashPaymentSession(changer, 2.50m);
        session.Start();
        changer.Insert(2m);
        Assert.False(session.Paid.IsCompleted);
        Assert.Equal(0.50m, session.Remaining);
        changer.Insert(0.50m);
        await session.Paid;
        Assert.False(changer.Accepting);

        var payout = await session.SettleAsync(0m);
        Assert.Equal(0m, payout.Requested);
        Assert.Empty(changer.Dispensed);
    }

    [Fact]
    public async Task Overpayment_is_given_back_after_dispensing()
    {
        // The old MonnayeurJofemar had this DispenseChange call commented out: customers lost their change.
        var changer = new FakeChanger();
        using var session = new CashPaymentSession(changer, 1.30m);
        session.Start();
        changer.Insert(2m);
        await session.Paid;

        var payout = await session.SettleAsync(0m);
        Assert.Equal(0.70m, payout.Paid);
        Assert.Equal(0m, payout.Owed);
    }

    [Fact]
    public async Task Items_not_dispensed_are_refunded_with_the_change()
    {
        var changer = new FakeChanger();
        using var session = new CashPaymentSession(changer, 3.00m);
        session.Start();
        changer.Insert(2m);
        changer.Insert(2m);
        await session.Paid;

        var payout = await session.SettleAsync(notDispensedValue: 1.20m);
        Assert.Equal(2.20m, payout.Requested);
        Assert.Equal(2.20m, payout.Paid);
    }

    [Fact]
    public async Task What_the_tubes_cannot_pay_is_reported_as_owed()
    {
        var changer = new FakeChanger { TubeTotal = 0.33m };
        using var session = new CashPaymentSession(changer, 1m);
        session.Start();
        changer.Insert(2m);
        await session.Paid;

        var payout = await session.SettleAsync(0m);
        Assert.Equal(0.30m, payout.Paid);  // rounded down to the 5-cent step
        Assert.Equal(0.70m, payout.Owed);
    }

    [Fact]
    public async Task Cancel_returns_everything_inserted()
    {
        var changer = new FakeChanger();
        using var session = new CashPaymentSession(changer, 5m);
        session.Start();
        changer.Insert(1m);
        changer.Insert(0.20m);

        var payout = await session.CancelAsync();
        Assert.Equal(1.20m, payout.Paid);
        Assert.False(changer.Accepting);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.Paid);
    }

    [Fact]
    public void Coins_after_payment_are_not_counted()
    {
        var changer = new FakeChanger();
        using var session = new CashPaymentSession(changer, 1m);
        session.Start();
        changer.Insert(1m);
        changer.Insert(1m); // changer disabled, should not happen, but must not double count
        Assert.Equal(1m, session.Inserted);
    }

    [Theory]
    [InlineData(0.33, 0.05, 0.30)]
    [InlineData(0.35, 0.05, 0.35)]
    [InlineData(1.99, 0.10, 1.90)]
    public void Rounds_down_to_the_change_step(decimal amount, decimal step, decimal expected) =>
        Assert.Equal(expected, CashPaymentSession.RoundDownToStep(amount, step));
}
