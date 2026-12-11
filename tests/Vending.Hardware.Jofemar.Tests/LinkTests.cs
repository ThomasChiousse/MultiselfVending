using Vending.Hardware.Jofemar.JConnect;

namespace Vending.Hardware.Jofemar.Tests;

public sealed class LinkTests : IAsyncLifetime
{
    private readonly FakeTransport _jsd = new();
    private readonly JConnectLink _link;

    public LinkTests() =>
        _link = new JConnectLink(_jsd, new JConnectLinkOptions { AckTimeout = TimeSpan.FromMilliseconds(300) });

    public Task InitializeAsync() => _link.StartAsync();
    public async Task DisposeAsync() => await _link.DisposeAsync();

    private static AppMessage Status0 => AppMessage.Csv(402, 100, 0);

    [Fact]
    public async Task Send_completes_when_the_jsd_acks()
    {
        var send = _link.SendAsync(Status0);
        var frame = await _jsd.NextFrameFromLinkAsync();
        Assert.Equal(FrameCode.Data, frame.Code);
        _jsd.JsdSends(JConnectFrame.Ack(frame.Id));
        await send.WaitAsync(TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task Frame_is_sent_three_times_then_the_send_fails()
    {
        var send = _link.SendAsync(Status0);
        var ids = new List<byte>();
        for (var i = 0; i < 3; i++) ids.Add((await _jsd.NextFrameFromLinkAsync()).Id);

        await Assert.ThrowsAsync<JConnectNotAcknowledgedException>(() => send);
        Assert.All(ids, id => Assert.Equal(ids[0], id)); // a retry keeps its id
    }

    [Fact]
    public async Task Nack_triggers_an_immediate_resend()
    {
        var send = _link.SendAsync(Status0);
        var first = await _jsd.NextFrameFromLinkAsync();
        _jsd.JsdSends(JConnectFrame.Nack(first.Id));
        var second = await _jsd.NextFrameFromLinkAsync(TimeSpan.FromMilliseconds(250)); // before the 300 ms ack timeout
        Assert.Equal(first.Id, second.Id);
        _jsd.JsdSends(JConnectFrame.Ack(second.Id));
        await send;
    }

    [Fact]
    public async Task Ack_for_another_frame_is_ignored()
    {
        var send = _link.SendAsync(Status0);
        var frame = await _jsd.NextFrameFromLinkAsync();
        _jsd.JsdSends(JConnectFrame.Ack(unchecked((byte)(frame.Id + 1))));
        Assert.Equal(frame.Id, (await _jsd.NextFrameFromLinkAsync()).Id); // retried after timeout
        _jsd.JsdSends(JConnectFrame.Ack(frame.Id));
        await send;
    }

    [Fact]
    public async Task Concurrent_sends_are_serialised_one_frame_in_flight()
    {
        var a = _link.SendAsync(Status0);
        var b = _link.SendAsync(AppMessage.Csv(402, 100, 1));
        var first = await _jsd.NextFrameFromLinkAsync();
        Assert.True(await _jsd.NothingWrittenWithinAsync(TimeSpan.FromMilliseconds(40)));
        _jsd.JsdSends(JConnectFrame.Ack(first.Id));
        var second = await _jsd.NextFrameFromLinkAsync();
        Assert.NotEqual(first.Id, second.Id);
        _jsd.JsdSends(JConnectFrame.Ack(second.Id));
        await Task.WhenAll(a, b);
    }

    [Fact]
    public async Task Incoming_data_is_acked_and_delivered_once_even_when_resent()
    {
        var answer = AppMessage.Csv(402, 201, 0, 1, 1, 1, 0, 1, " 2.0").Encode();
        var frame = new JConnectFrame(FrameCode.Data, 0x42, answer);

        _jsd.JsdSends(frame);
        _jsd.JsdSends(frame); // JSD did not see our ACK and resends

        Assert.Equal(JConnectFrame.Ack(0x42).Code, (await _jsd.NextFrameFromLinkAsync()).Code);
        Assert.Equal(FrameCode.Ack, (await _jsd.NextFrameFromLinkAsync()).Code);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        var msg = await _link.Incoming.ReadAsync(cts.Token);
        Assert.Equal(201, msg.Opcode);
        Assert.False(_link.Incoming.TryRead(out _));
    }

    [Fact]
    public async Task Corrupt_incoming_frame_is_nacked()
    {
        var bytes = new JConnectFrame(FrameCode.Data, 0x10, AppMessage.Csv(402, 201, 0).Encode()).Encode();
        bytes[5] ^= 0xFF;
        _jsd.JsdSends(bytes);
        var reply = await _jsd.NextFrameFromLinkAsync();
        Assert.Equal(FrameCode.Nack, reply.Code);
        Assert.Equal(0x10, reply.Id);
    }

    [Fact]
    public async Task A_temperature_command_the_jsd_did_not_acknowledge_is_sent_once_more()
    {
        var monitor = new Vision.JofemarMachineMonitor(new Vision.VisionClient(_link), [0]) { RetryDelay = TimeSpan.FromMilliseconds(50) };
        var send = monitor.SetTemperatureAsync(0, 4m, coolUnitOn: true);
        for (var i = 0; i < 3; i++) await _jsd.NextFrameFromLinkAsync(); // first command: never acknowledged
        var again = await _jsd.NextFrameFromLinkAsync(TimeSpan.FromSeconds(2));
        _jsd.JsdSends(JConnectFrame.Ack(again.Id));
        await send.WaitAsync(TimeSpan.FromSeconds(1));
    }
}
