using System.Globalization;

namespace Vending.Domain.Stock;

/// <summary>
/// Physical location of a channel as the JSD sees it: machine 0–3, tray 11 (bottom) – 18 (top), channel 0–9 (left to right).
/// </summary>
public readonly record struct ChannelAddress
{
    public ChannelAddress(int machine, int tray, int channel)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(machine, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(machine, 3);
        ArgumentOutOfRangeException.ThrowIfLessThan(tray, 11);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(tray, 18);
        ArgumentOutOfRangeException.ThrowIfLessThan(channel, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(channel, 9);
        Machine = machine; Tray = tray; Channel = channel;
    }

    public int Machine { get; }
    public int Tray { get; }
    public int Channel { get; }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Machine}.{Tray}.{Channel}");
}
