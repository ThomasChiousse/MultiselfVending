namespace Vending.Hardware.Abstractions.AgeCheck;

/// <summary>Age estimated by a camera: the median of the <see cref="Readings"/> taken on the same face.</summary>
public sealed record AgeEstimate(int Age, int Readings, int? TrackingNumber = null);

/// <summary>Camera estimating the age of the person in front of the kiosk (ICU).</summary>
public interface IAgeEstimator
{
    string Name { get; }

    /// <summary>
    /// Looks for a face for at most <paramref name="timeout"/>. Null when nobody valid was seen (no face, spoof,
    /// device not ready or unreachable): never throws for device problems.
    /// </summary>
    Task<AgeEstimate?> EstimateAsync(TimeSpan timeout, CancellationToken cancellationToken = default);
}
