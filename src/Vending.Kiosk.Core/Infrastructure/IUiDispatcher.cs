namespace Vending.Kiosk.Core.Infrastructure;

/// <summary>Runs work on the UI thread. Hardware events arrive on background threads; screens must not be touched from there.</summary>
public interface IUiDispatcher
{
    void Post(Action action);
}

/// <summary>For tests and headless runs: executes immediately.</summary>
public sealed class ImmediateDispatcher : IUiDispatcher
{
    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        action();
    }
}
