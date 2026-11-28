using Vending.Domain.Stock;
using Vending.Hardware.Abstractions.Dispensing;

namespace Vending.Application.Dispensing;

/// <summary>
/// Durable record of each dispense attempt, written as it happens, so a crash mid-sale can be resolved on restart
/// (which units fell, which tokens to ask the JSD about) and the card captured or released correctly.
/// </summary>
public interface IDispenseJournal
{
    void AttemptStarted(Guid attemptId, int productId, ChannelAddress channel);
    void TokenAssigned(Guid attemptId, string token);
    void LeftChannel(Guid attemptId);
    void AttemptFinished(Guid attemptId, DispenseResult result);
}

public sealed class NullDispenseJournal : IDispenseJournal
{
    public static readonly NullDispenseJournal Instance = new();
    public void AttemptStarted(Guid attemptId, int productId, ChannelAddress channel) { }
    public void TokenAssigned(Guid attemptId, string token) { }
    public void LeftChannel(Guid attemptId) { }
    public void AttemptFinished(Guid attemptId, DispenseResult result) { }
}
