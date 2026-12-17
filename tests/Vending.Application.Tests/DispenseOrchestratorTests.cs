using System.Collections.Concurrent;
using Vending.Application.Dispensing;
using Vending.Domain.Stock;
using Vending.Hardware.Abstractions.Dispensing;

namespace Vending.Application.Tests;

public class DispenseOrchestratorTests
{
    private static readonly DateOnly Today = new(2026, 11, 30);
    private static ChannelAddress A(int tray, int ch) => new(0, tray, ch);

    /// <summary>Fake machine: each channel has a scripted behaviour; records the order requests were sent in.</summary>
    private sealed class FakeDispenser : IDispenser
    {
        public ConcurrentQueue<ChannelAddress> Sent { get; } = new();
        public Dictionary<ChannelAddress, Func<DispenseResult>> Behaviour { get; } = [];
        public int MaxInFlight { get; private set; }
        private int _inFlight;
        public TimeSpan Delay { get; init; } = TimeSpan.FromMilliseconds(5);

        public async Task<DispenseResult> DispenseAsync(DispenseRequest request, IDispenseObserver observer, CancellationToken cancellationToken = default)
        {
            Sent.Enqueue(request.Channel);
            var now = Interlocked.Increment(ref _inFlight);
            lock (this) MaxInFlight = Math.Max(MaxInFlight, now);
            try
            {
                observer.TokenAssigned("T");
                await Task.Delay(Delay, cancellationToken);
                var result = Behaviour.TryGetValue(request.Channel, out var b) ? b() : new DispenseResult(DispenseOutcome.Delivered, false, "ok");
                if (result.Outcome == DispenseOutcome.Delivered || result.Detail == "fell") observer.LeftChannel();
                return result;
            }
            finally { Interlocked.Decrement(ref _inFlight); }
        }
    }

    private static readonly DispenseResult Jammed = new(DispenseOutcome.NotDispensed, true, "motor");

    private static ProductDispenseInfo Light(int _) => new(false);

    [Fact]
    public async Task Delivers_everything_and_decrements_stock()
    {
        var inventory = new Inventory([new ChannelStock(A(11, 0), [new(1, 3, null)]), new ChannelStock(A(12, 0), [new(2, 2, null)])]);
        var report = await new DispenseOrchestrator(new FakeDispenser()).RunAsync(inventory,
            new Dictionary<int, int> { [1] = 2, [2] = 1 }, Light, Today);

        Assert.True(report.IsComplete);
        Assert.Equal(1, inventory[A(11, 0)].TotalUnits);
        Assert.Equal(1, inventory[A(12, 0)].TotalUnits);
    }

    [Fact]
    public async Task Failed_channel_is_blocked_and_the_unit_comes_from_another_channel()
    {
        var bad = new ChannelStock(A(11, 0), [new(1, 5, Today)]);          // expires first → planned first
        var good = new ChannelStock(A(13, 2), [new(1, 5, Today.AddDays(9))]);
        var machine = new FakeDispenser();
        machine.Behaviour[A(11, 0)] = () => Jammed;

        var report = await new DispenseOrchestrator(machine).RunAsync(new Inventory([bad, good]),
            new Dictionary<int, int> { [1] = 1 }, Light, Today);

        Assert.True(report.IsComplete);
        Assert.True(bad.IsBlocked);
        Assert.Equal(5, bad.TotalUnits);   // nothing left the jammed channel
        Assert.Equal(4, good.TotalUnits);
        Assert.Equal([A(11, 0), A(13, 2)], machine.Sent);
    }

    [Fact]
    public async Task Units_behind_a_failed_one_in_the_same_channel_are_skipped_then_replanned()
    {
        var mixed = new ChannelStock(A(11, 0), [new(1, 1, null), new(2, 3, null)]);
        var other = new ChannelStock(A(14, 0), [new(2, 3, null)]);
        var machine = new FakeDispenser();
        var first = true;
        machine.Behaviour[A(11, 0)] = () => { var r = first ? Jammed : new DispenseResult(DispenseOutcome.Delivered, false, "ok"); first = false; return r; };

        var report = await new DispenseOrchestrator(machine).RunAsync(new Inventory([mixed, other]),
            new Dictionary<int, int> { [1] = 1, [2] = 2 }, Light, Today);

        // Product 1 only existed in front of the jammed channel: not delivered. Product 2 came from tray 14.
        Assert.Equal(1, report.NotDelivered[1]);
        Assert.Equal(2, report.Delivered[2]);
        Assert.Contains(report.Attempts, a => a.Skipped);
        Assert.Equal(1, other.TotalUnits);
    }

    [Fact]
    public async Task Unknown_after_the_unit_fell_counts_as_delivered_and_is_not_retried()
    {
        var ch = new ChannelStock(A(11, 0), [new(1, 5, null)]);
        var machine = new FakeDispenser();
        machine.Behaviour[A(11, 0)] = () => new DispenseResult(DispenseOutcome.Unknown, false, "fell");

        var report = await new DispenseOrchestrator(machine).RunAsync(new Inventory([ch]), new Dictionary<int, int> { [1] = 1 }, Light, Today);

        Assert.True(report.IsComplete);
        Assert.Single(report.NeedsAttention);
        Assert.Single(machine.Sent);
        Assert.Equal(4, ch.TotalUnits);
    }

    [Fact]
    public async Task Unknown_before_anything_moved_is_not_delivered_and_not_retried()
    {
        var a = new ChannelStock(A(11, 0), [new(1, 5, null)]);
        var b = new ChannelStock(A(12, 0), [new(1, 5, null)]);
        var machine = new FakeDispenser();
        machine.Behaviour[A(11, 0)] = () => new DispenseResult(DispenseOutcome.Unknown, false, "lost");

        var report = await new DispenseOrchestrator(machine).RunAsync(new Inventory([a, b]), new Dictionary<int, int> { [1] = 1 }, Light, Today);

        Assert.Equal(1, report.NotDelivered[1]);
        Assert.Single(machine.Sent);   // no second attempt: it might still fall
        Assert.True(a.IsBlocked);
    }

    [Fact]
    public async Task Sends_several_requests_at_once_but_respects_the_limit()
    {
        var channels = Enumerable.Range(0, 6).Select(i => new ChannelStock(A(11, i), [new(1, 1, null)]));
        var machine = new FakeDispenser { Delay = TimeSpan.FromMilliseconds(400) }; // long enough to overlap even on a busy machine
        var report = await new DispenseOrchestrator(machine, new DispenseOrchestratorOptions { MaxConcurrentDispenses = 3 })
            .RunAsync(new Inventory(channels), new Dictionary<int, int> { [1] = 6 }, Light, Today);

        Assert.True(report.IsComplete);
        Assert.Equal(3, machine.MaxInFlight);
    }

    [Fact]
    public async Task Heavy_products_are_requested_first()
    {
        var light = new ChannelStock(A(11, 0), [new(1, 1, null)]);
        var heavy = new ChannelStock(A(15, 0), [new(2, 1, null)]);
        var machine = new FakeDispenser();
        await new DispenseOrchestrator(machine, new DispenseOrchestratorOptions { MaxConcurrentDispenses = 1 })
            .RunAsync(new Inventory([light, heavy]), new Dictionary<int, int> { [1] = 1, [2] = 1 }, id => new(id == 2), Today);

        Assert.Equal([A(15, 0), A(11, 0)], machine.Sent);
    }

    [Fact]
    public async Task Nothing_available_means_nothing_sent()
    {
        var machine = new FakeDispenser();
        var report = await new DispenseOrchestrator(machine).RunAsync(new Inventory([new ChannelStock(A(11, 0))]),
            new Dictionary<int, int> { [1] = 1 }, Light, Today);
        Assert.False(report.IsComplete);
        Assert.Empty(machine.Sent);
    }

    [Fact]
    public async Task Without_blocking_a_stuck_channel_is_skipped_for_the_sale_then_back_on_sale()
    {
        var bad = new ChannelStock(A(11, 0), [new(1, 5, Today)]);
        var good = new ChannelStock(A(13, 2), [new(1, 5, Today.AddDays(9))]);
        var machine = new FakeDispenser();
        machine.Behaviour[A(11, 0)] = () => Jammed;
        var options = new DispenseOrchestratorOptions { BlockChannelAfterFailure = false };

        var report = await new DispenseOrchestrator(machine, options).RunAsync(new Inventory([bad, good]),
            new Dictionary<int, int> { [1] = 1 }, Light, Today);

        Assert.True(report.IsComplete);
        Assert.Equal([A(11, 0), A(13, 2)], machine.Sent); // not retried in the same sale
        Assert.False(bad.IsBlocked);                       // but still on sale for the next one
        Assert.False(report.Attempts[0].Result!.ChannelUnusable);
    }

    [Fact]
    public async Task Without_blocking_a_channel_that_is_not_connected_is_still_blocked()
    {
        var bad = new ChannelStock(A(11, 0), [new(1, 5, Today)]);
        var good = new ChannelStock(A(13, 2), [new(1, 5, Today.AddDays(9))]);
        var machine = new FakeDispenser();
        machine.Behaviour[A(11, 0)] = () => new DispenseResult(DispenseOutcome.NotDispensed, true, "not connected", ChannelMissing: true);

        await new DispenseOrchestrator(machine, new DispenseOrchestratorOptions { BlockChannelAfterFailure = false })
            .RunAsync(new Inventory([bad, good]), new Dictionary<int, int> { [1] = 1 }, Light, Today);

        Assert.True(bad.IsBlocked);
    }
}
