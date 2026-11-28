using System.Globalization;
using Vending.Domain.Stock;
using Vending.Hardware.Jofemar.JConnect;

namespace Vending.Hardware.Jofemar.Vision;

/// <summary>Turns application 402 messages from the JSD into typed events. Never throws on malformed input.</summary>
public static class VisionCodec
{
    public static VisionEvent Decode(AppMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var d = message.Fields;
        return message.Opcode switch
        {
            200 => new FormatWarning(d),
            201 => new MachineStatusReport(Int(d, 0), Int(d, 1), Int(d, 2) == 1, Int(d, 3) == 1,
                (MachineAvailability)Int(d, 4), Int(d, 5) == 1, Temp(d, 6)),
            202 => new ChannelStatusReport(Int(d, 0), Int(d, 1), Int(d, 2), (ChannelState)Int(d, 3)),
            203 => new SelectionStatusReport(Int(d, 0), Int(d, 1)),
            204 => new DispenseStatusReport(Str(d, 0), (DispenseState)Int(d, 1), Channel(Str(d, 2)),
                NullableInt(d, 3) is { } detail ? (DispenseDetail)detail : null),
            207 => new MachineIdentificationReport(Int(d, 0), Str(d, 1), Str(d, 2), Str(d, 3)),
            208 => new MachineTemperatureReport(Int(d, 0), Temp(d, 1), Temp(d, 2), Temp(d, 3),
                NullableInt(d, 4) is { } cool ? cool == 1 : null),
            209 => new MachineEventReport(Int(d, 0), Int(d, 1), Int(d, 2) == 1),
            215 => new FaultStatusReport(Int(d, 0), Int(d, 1), Int(d, 2), NullableInt(d, 3), NullableInt(d, 4),
                NullableInt(d, 5), d.Count > 6 ? d[6] : null),
            216 => new DispenseQueueReport(Int(d, 0), Int(d, 1), Int(d, 2)),
            219 => new ActiveFaultsReport(Int(d, 0), d.Skip(1).Select(f => ParseInt(f) ?? 0).Where(f => f != 0).ToList()),
            220 => new JsdResetReport(Int(d, 0)),
            300 or 301 or 302 => new LicenseError(message.Opcode, d),
            _ => new OtherVisionAnswer(message.Opcode, d),
        };
    }

    /// <summary>Temperatures are sent as "+03.5" / "-01.0".</summary>
    public static string FormatTemperature(decimal celsius) =>
        (celsius < 0 ? "-" : "+") + Math.Abs(celsius).ToString("00.0", CultureInfo.InvariantCulture);

    private static string Str(IReadOnlyList<string> d, int i) => i < d.Count ? d[i].Trim() : string.Empty;
    private static int Int(IReadOnlyList<string> d, int i) => NullableInt(d, i) ?? 0;
    private static int? NullableInt(IReadOnlyList<string> d, int i) => i < d.Count ? ParseInt(d[i]) : null;
    private static int? ParseInt(string s) => int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

    private static decimal? Temp(IReadOnlyList<string> d, int i) =>
        i < d.Count && decimal.TryParse(d[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    /// <summary>Op. 204 data 3 is "machine.tray.channel".</summary>
    private static ChannelAddress? Channel(string s)
    {
        var p = s.Split('.');
        if (p.Length != 3 || ParseInt(p[0]) is not { } m || ParseInt(p[1]) is not { } t || ParseInt(p[2]) is not { } c) return null;
        try { return new ChannelAddress(m, t, c); }
        catch (ArgumentOutOfRangeException) { return null; }
    }
}
