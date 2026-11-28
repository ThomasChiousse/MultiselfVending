using System.Collections.Concurrent;
using Vending.Domain.Stock;
using Vending.Hardware.Abstractions.Machines;

namespace Vending.Hardware.Simulators;

/// <summary>Channels "physically plugged" in the simulated machines; the panel plugs and unplugs them.</summary>
public sealed class SimulatedChannelLayout : IChannelDetector
{
    private readonly ConcurrentDictionary<ChannelAddress, bool> _plugged = new();
    private int _seeded;

    /// <summary>First call wins: the layout starts as the channels the database knows.</summary>
    public void SeedOnce(IEnumerable<ChannelAddress> channels)
    {
        if (Interlocked.Exchange(ref _seeded, 1) == 1) return;
        foreach (var c in channels) _plugged[c] = true;
    }

    public void Plug(ChannelAddress channel) => _plugged[channel] = true;
    public void Unplug(ChannelAddress channel) => _plugged.TryRemove(channel, out _);
    public IReadOnlyCollection<ChannelAddress> Plugged => _plugged.Keys.ToList();

    public async Task<IReadOnlySet<ChannelAddress>> DetectAsync(int machine, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        for (var i = 1; i <= 4; i++)
        {
            await Task.Delay(50, cancellationToken).ConfigureAwait(false);
            progress?.Report(i / 4.0);
        }
        var found = _plugged.Keys.Where(c => c.Machine == machine).ToHashSet();
        if (found.Count == 0) throw new ChannelDetectionException($"Machine {machine}: no channel plugged.");
        return found;
    }
}
