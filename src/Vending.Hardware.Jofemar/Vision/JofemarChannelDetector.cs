using System.Collections.Concurrent;
using Vending.Domain.Stock;
using Vending.Hardware.Abstractions.Machines;

namespace Vending.Hardware.Jofemar.Vision;

/// <summary>
/// Asks the JSD about every tray (11–18) × channel (0–9) position of a machine (op. 101 → 202).
/// Requests are sent back to back (each only waits for its ACK) and the answers collected as they come,
/// which keeps a full machine scan to a few seconds at 9600 baud.
/// </summary>
public sealed class JofemarChannelDetector(VisionClient client, TimeSpan? answerTimeout = null) : IChannelDetector
{
    private readonly TimeSpan _timeout = answerTimeout ?? TimeSpan.FromSeconds(4);

    public async Task<IReadOnlySet<ChannelAddress>> DetectAsync(int machine, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        var positions = (from tray in Enumerable.Range(11, 8) from ch in Enumerable.Range(0, 10) select new ChannelAddress(machine, tray, ch)).ToList();
        var answers = new ConcurrentDictionary<ChannelAddress, ChannelState>();
        void Handler(object? _, VisionEvent e)
        {
            if (e is ChannelStatusReport r && r.Machine == machine && r.Tray is >= 11 and <= 18 && r.Channel is >= 0 and <= 9)
                answers[new ChannelAddress(r.Machine, r.Tray, r.Channel)] = r.State;
        }

        client.EventReceived += Handler;
        try
        {
            for (var i = 0; i < positions.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await client.RequestChannelStatusAsync(positions[i]).ConfigureAwait(false);
                progress?.Report(0.8 * (i + 1) / positions.Count);
            }

            var deadline = DateTime.UtcNow + _timeout;
            while (answers.Count < positions.Count && DateTime.UtcNow < deadline)
            {
                await Task.Delay(50, cancellationToken).ConfigureAwait(false);
                progress?.Report(0.8 + 0.2 * answers.Count / positions.Count);
            }
        }
        finally
        {
            client.EventReceived -= Handler;
        }

        if (answers.Count < positions.Count)
            throw new ChannelDetectionException($"Machine {machine}: {positions.Count - answers.Count} position(s) did not answer.");

        var connected = answers.Where(a => a.Value != ChannelState.NotConnected).Select(a => a.Key).ToHashSet();
        if (connected.Count == 0)
            throw new ChannelDetectionException($"Machine {machine}: no channel answered as connected (machine off or not reachable?).");
        progress?.Report(1);
        return connected;
    }
}
