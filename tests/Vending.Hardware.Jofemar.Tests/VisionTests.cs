using Vending.Domain.Stock;
using Vending.Hardware.Jofemar.JConnect;
using Vending.Hardware.Jofemar.Vision;

namespace Vending.Hardware.Jofemar.Tests;

public class VisionTests
{
    private static VisionEvent Decode(ushort op, string payload) =>
        VisionCodec.Decode(new AppMessage(402, op, System.Text.Encoding.ASCII.GetBytes(payload)));

    [Fact]
    public void Machine_status_from_the_jofemar_example()
    {
        var s = Assert.IsType<MachineStatusReport>(Decode(201, "0,1,1,1,0,1, 2.0"));
        Assert.True(s.IsConnected && s.InService && s.DoorClosed && s.LightOn);
        Assert.Equal(MachineAvailability.Free, s.Availability);
        Assert.Equal(2.0m, s.Temperature);
    }

    [Fact]
    public void Dispense_status_with_channel_and_extended_detail()
    {
        var d = Assert.IsType<DispenseStatusReport>(Decode(204, "30,9,0.11.0,5"));
        Assert.Equal("30", d.Token);
        Assert.Equal(DispenseState.Failed, d.State);
        Assert.Equal(new ChannelAddress(0, 11, 0), d.Channel);
        Assert.Equal(DispenseDetail.SoldOut, d.Detail);
        Assert.True(d.State.IsFinal());
    }

    [Fact]
    public void Dispense_status_without_optional_fields()
    {
        var d = Assert.IsType<DispenseStatusReport>(Decode(204, "AB,0"));
        Assert.Null(d.Channel);
        Assert.Null(d.Detail);
        Assert.False(d.State.IsFinal());
    }

    [Fact]
    public void Garbage_does_not_throw()
    {
        Assert.IsType<DispenseStatusReport>(Decode(204, ",,x.y.z,"));
        Assert.IsType<OtherVisionAnswer>(Decode(299, "whatever"));
        Assert.IsType<MachineStatusReport>(Decode(201, ""));
    }

    [Fact]
    public void Active_faults_list_and_license_errors()
    {
        Assert.Equal([3, 5], Assert.IsType<ActiveFaultsReport>(Decode(219, "0,3,5")).Faults);
        Assert.Empty(Assert.IsType<ActiveFaultsReport>(Decode(219, "1")).Faults);
        Assert.Equal(301, Assert.IsType<LicenseError>(Decode(301, "155")).Code);
    }

    [Theory]
    [InlineData(3.5, "+03.5")]
    [InlineData(-1, "-01.0")]
    [InlineData(12.25, "+12.3")]
    public void Temperature_format_matches_the_spec(decimal value, string expected) =>
        Assert.Equal(expected, VisionCodec.FormatTemperature(value));

    [Fact]
    public void Tokens_are_five_alphanumerics_unique_and_wrap()
    {
        var tokens = new DispenseTokens(seed: 36L * 36 * 36 * 36 * 36 - 2);
        var list = Enumerable.Range(0, 5).Select(_ => tokens.Next()).ToList();
        Assert.Equal(["ZZZZZ", "00000", "00001", "00002", "00003"], list);
        Assert.All(list, t => Assert.Matches("^[0-9A-Z]{5}$", t));
    }

    [Fact]
    public async Task Client_sends_op155_with_all_extended_fields()
    {
        var jsd = new FakeTransport();
        await using var link = new JConnectLink(jsd);
        await link.StartAsync();
        var client = new VisionClient(link);

        var send = client.DispenseFromChannelAsync("A1B2C", new ChannelAddress(1, 14, 3), 20, 1, heavyOrFragile: true,
            new ElevatorSettings(Upper: true, AdjustMilliseconds: 50));
        var frame = await jsd.NextFrameFromLinkAsync();
        jsd.JsdSends(JConnectFrame.Ack(frame.Id));
        await send;

        Assert.True(AppMessage.TryDecode(frame.Data, out var msg));
        Assert.Equal(155, msg!.Opcode);
        Assert.Equal("A1B2C,1,14,3,20,1,1,1,50", msg.PayloadText);
    }

    [Fact]
    public async Task Client_raises_typed_events_and_wait_for_matches()
    {
        var jsd = new FakeTransport();
        await using var link = new JConnectLink(jsd);
        await link.StartAsync();
        var client = new VisionClient(link);
        using var cts = new CancellationTokenSource();
        var pump = client.RunAsync(cts.Token);

        var waiting = client.WaitForAsync<DispenseStatusReport>(d => d.Token == "T2" && d.State.IsFinal(), TimeSpan.FromSeconds(2));
        jsd.JsdSends(new JConnectFrame(FrameCode.Data, 1, AppMessage.Csv(402, 204, "T1", 3).Encode()));
        jsd.JsdSends(new JConnectFrame(FrameCode.Data, 2, AppMessage.Csv(402, 204, "T2", 1).Encode()));
        jsd.JsdSends(new JConnectFrame(FrameCode.Data, 3, AppMessage.Csv(402, 204, "T2", 3, "0.11.2", 0).Encode()));

        var done = await waiting;
        Assert.Equal(DispenseState.Collected, done.State);
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pump);
    }
}
