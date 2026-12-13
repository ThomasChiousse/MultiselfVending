using Vending.Hardware.Abstractions.AgeCheck;

namespace Vending.Hardware.Simulators;

/// <summary>Age camera of the developer panel: <see cref="NextAge"/> is the age it will "see" (null = nobody).</summary>
public sealed class SimulatedAgeEstimator : IAgeEstimator
{
    public string Name => "simulated ICU";
    public int? NextAge { get; set; }
    public TimeSpan Delay { get; set; } = TimeSpan.FromMilliseconds(800);
    public int Scans { get; private set; }

    public async Task<AgeEstimate?> EstimateAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        Scans++;
        await Task.Delay(Delay < timeout ? Delay : timeout, cancellationToken).ConfigureAwait(false);
        return NextAge is { } age ? new AgeEstimate(age, 3) : null;
    }
}
