using Vending.Domain.Stock;

namespace Vending.Hardware.Abstractions.Machines;

/// <summary>A machine that could not be scanned: nothing must be changed for it.</summary>
public sealed class ChannelDetectionException(string message) : Exception(message);

/// <summary>Finds which channels are physically plugged on each tray of a machine.</summary>
public interface IChannelDetector
{
    /// <summary>
    /// Connected channels of <paramref name="machine"/> (a sold-out or faulty channel is still connected).
    /// Throws <see cref="ChannelDetectionException"/> when the answer is incomplete or the machine looks unreachable.
    /// </summary>
    Task<IReadOnlySet<ChannelAddress>> DetectAsync(int machine, IProgress<double>? progress = null, CancellationToken cancellationToken = default);
}
