using Vending.Domain.Stock;
using Vending.Hardware.Abstractions.Dispensing;
using Vending.Hardware.Jofemar.JConnect;
using Vending.Hardware.Jofemar.Vision;

namespace Vending.Hardware.Jofemar.Tests;

public sealed class JofemarDispenserTests : IAsyncLifetime
{
    private readonly FakeTransport _transport = new();
    private JConnectLink _link = null!;
    private VisionClient _client = null!;
    private readonly CancellationTokenSource _pump = new();

    public async Task InitializeAsync()
    {
        _link = new JConnectLink(_transport);
        await _link.StartAsync();
        _client = new VisionClient(_link);
        _ = _client.RunAsync(_pump.Token);
    }

    public async Task DisposeAsync()
    {
        await _pump.CancelAsync();
        await _link.DisposeAsync();
        _pump.Dispose();
    }

    private sealed class Recorder : IDispenseObserver
    {
        public List<string> Tokens { get; } = [];
        public int LeftChannelCount { get; private set; }
        public void TokenAssigned(string token) => Tokens.Add(token);
        public void LeftChannel() => LeftChannelCount++;
    }

    private JofemarDispenser Dispenser(TimeSpan? max = null) => new(_client, new DispenseTokens(seed: 0),
        new JofemarDispenserOptions { RequeueDelay = TimeSpan.FromMilliseconds(10), MaxDispenseDuration = max ?? TimeSpan.FromSeconds(5) });

    private static readonly DispenseRequest Request = new(new ChannelAddress(0, 11, 0), HeavyOrFragile: false);

    private static string Token(AppMessage m) => m.Fields[0];

    [Fact]
    public async Task Normal_sale_is_delivered_and_left_channel_reported_once()
    {
        await using var jsd = new ScriptedJsd(_transport, m => m.Opcode == 155
            ? [ScriptedJsd.Status(Token(m), 0), ScriptedJsd.Status(Token(m), 1), ScriptedJsd.Status(Token(m), 2),
               ScriptedJsd.Status(Token(m), 2), ScriptedJsd.Status(Token(m), 3)]
            : []);
        var rec = new Recorder();
        var result = await Dispenser().DispenseAsync(Request, rec);

        Assert.Equal(DispenseOutcome.Delivered, result.Outcome);
        Assert.Equal(1, rec.LeftChannelCount);
        Assert.Equal("00001,0,11,0,20,1,0,0,0", jsd.Received.Single().PayloadText);
    }

    [Fact]
    public async Task Not_collected_in_time_still_counts_as_delivered()
    {
        await using var jsd = new ScriptedJsd(_transport, m => [ScriptedJsd.Status(Token(m), 2), ScriptedJsd.Status(Token(m), 10)]);
        var result = await Dispenser().DispenseAsync(Request, new Recorder());
        Assert.Equal(DispenseOutcome.Delivered, result.Outcome);
    }

    [Fact]
    public async Task Failed_channel_is_not_dispensed_and_unusable()
    {
        await using var jsd = new ScriptedJsd(_transport, m => [ScriptedJsd.Status(Token(m), 1), ScriptedJsd.Status(Token(m), 9, detail: 4)]);
        var rec = new Recorder();
        var result = await Dispenser().DispenseAsync(Request, rec);
        Assert.Equal(DispenseOutcome.NotDispensed, result.Outcome);
        Assert.True(result.ChannelUnusable);
        Assert.Equal(0, rec.LeftChannelCount);
    }

    [Fact]
    public async Task Sold_out_resets_the_machine_flag()
    {
        await using var jsd = new ScriptedJsd(_transport, m => m.Opcode == 155 ? [ScriptedJsd.Status(Token(m), 4, detail: 5)] : []);
        var result = await Dispenser().DispenseAsync(Request, new Recorder());
        Assert.True(result.ChannelUnusable);
        await Task.Delay(50);
        Assert.Contains(jsd.Received, m => m.Opcode == 108 && m.PayloadText == "0");
    }

    [Fact]
    public async Task Queue_full_is_retried_with_a_new_token()
    {
        var calls = 0;
        await using var jsd = new ScriptedJsd(_transport, m => ++calls == 1
            ? [ScriptedJsd.Status(Token(m), 6)]
            : [ScriptedJsd.Status(Token(m), 2), ScriptedJsd.Status(Token(m), 3)]);
        var rec = new Recorder();
        var result = await Dispenser().DispenseAsync(Request, rec);
        Assert.Equal(DispenseOutcome.Delivered, result.Outcome);
        Assert.Equal(2, rec.Tokens.Distinct().Count());
    }

    [Fact]
    public async Task Silence_after_the_product_fell_is_unknown_but_stock_was_decremented()
    {
        await using var jsd = new ScriptedJsd(_transport, m => [ScriptedJsd.Status(Token(m), 2)]);
        var rec = new Recorder();
        var result = await Dispenser(TimeSpan.FromMilliseconds(300)).DispenseAsync(Request, rec);
        Assert.Equal(DispenseOutcome.Unknown, result.Outcome);
        Assert.Equal(1, rec.LeftChannelCount);
    }

    [Fact]
    public async Task Reports_for_other_tokens_are_ignored()
    {
        await using var jsd = new ScriptedJsd(_transport, m => [ScriptedJsd.Status("ZZZZZ", 4), ScriptedJsd.Status(Token(m), 2), ScriptedJsd.Status(Token(m), 3)]);
        var result = await Dispenser().DispenseAsync(Request, new Recorder());
        Assert.Equal(DispenseOutcome.Delivered, result.Outcome);
    }
}
