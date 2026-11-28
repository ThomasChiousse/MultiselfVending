using Vending.Application.Dispensing;
using Vending.Domain.Stock;
using Vending.Hardware.Abstractions.Dispensing;

namespace Vending.Application.Sales;

public enum SaleStage { WaitingForPayment, Dispensing, Completing, Done }

/// <summary>What the screens need to show during a sale. Called from background threads.</summary>
public interface ISaleProgress
{
    void Stage(SaleStage stage);
    void UnitStarted(Guid attemptId, int productId);
    void UnitLeftChannel(Guid attemptId);
    void UnitFinished(Guid attemptId, DispenseResult result);
}

/// <summary>Forwards dispense journal calls to the durable journal first, then to the screen.</summary>
internal sealed class ProgressJournal(IDispenseJournal inner, ISaleProgress? progress) : IDispenseJournal
{
    public void AttemptStarted(Guid attemptId, int productId, ChannelAddress channel)
    {
        inner.AttemptStarted(attemptId, productId, channel);
        progress?.UnitStarted(attemptId, productId);
    }

    public void TokenAssigned(Guid attemptId, string token) => inner.TokenAssigned(attemptId, token);

    public void LeftChannel(Guid attemptId)
    {
        inner.LeftChannel(attemptId);
        progress?.UnitLeftChannel(attemptId);
    }

    public void AttemptFinished(Guid attemptId, DispenseResult result)
    {
        inner.AttemptFinished(attemptId, result);
        progress?.UnitFinished(attemptId, result);
    }
}
