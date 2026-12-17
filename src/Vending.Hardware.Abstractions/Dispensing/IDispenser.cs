using Vending.Domain.Stock;

namespace Vending.Hardware.Abstractions.Dispensing;

public enum DispenseOutcome
{
    /// <summary>The product fell and reached the customer side (collected, or left in the hatch after the timeout).</summary>
    Delivered,

    /// <summary>Nothing left the channel. Safe to retry on another channel and not to charge.</summary>
    NotDispensed,

    /// <summary>We lost track (no final status, token unknown to the JSD). Not charged, raised as an alert.</summary>
    Unknown,
}

/// <param name="Speed">Null = configured default.</param>
public sealed record DispenseRequest(ChannelAddress Channel, bool HeavyOrFragile, int? Speed = null, int? PostDispenseTenths = null);

/// <param name="ChannelUnusable">The channel should be taken out of service until a refill or reset (fault, not connected, sold out).</param>
/// <param name="ChannelMissing">The channel cannot work at all (not connected, selection not configured): blocked even
/// when the kiosk is set not to block channels after a failed dispense.</param>
public sealed record DispenseResult(DispenseOutcome Outcome, bool ChannelUnusable, string Detail, bool ChannelMissing = false);

/// <summary>Callbacks during one dispense, used to journal progress (crash recovery) and update stock.</summary>
public interface IDispenseObserver
{
    /// <summary>A request was sent under this token (called again for each retry).</summary>
    void TokenAssigned(string token);

    /// <summary>The unit physically left the channel: stock must be decremented even if the customer never collects it.</summary>
    void LeftChannel();
}

/// <summary>Dispenses one unit from one channel and completes when its fate is final. Many may run at once.</summary>
public interface IDispenser
{
    Task<DispenseResult> DispenseAsync(DispenseRequest request, IDispenseObserver observer, CancellationToken cancellationToken = default);
}
