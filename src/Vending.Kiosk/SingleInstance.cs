using System.Threading;

namespace Vending.Kiosk;

/// <summary>
/// One kiosk per PC: a second start (double-clicked shortcut, scheduled task firing again) would fight the first
/// one for the COM ports and the payment terminal. The second instance wakes the first one, which comes to the
/// front, and closes.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private const string Name = @"Global\Multiself.Vending.Kiosk";
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _wakeUp;
    private RegisteredWaitHandle? _listening;
    private bool _owned;

    private SingleInstance(Mutex mutex, EventWaitHandle wakeUp, bool owned)
    {
        _mutex = mutex;
        _wakeUp = wakeUp;
        _owned = owned;
    }

    /// <summary>Null when another kiosk is already running (it has been asked to come to the front).</summary>
    public static SingleInstance? TryStart()
    {
        var mutex = new Mutex(initiallyOwned: true, Name, out var createdNew);
        var wakeUp = new EventWaitHandle(false, EventResetMode.AutoReset, Name + ".WakeUp");
        if (createdNew) return new SingleInstance(mutex, wakeUp, owned: true);

        // The first kiosk may have crashed without releasing it: then the mutex is ours ("abandoned").
        try
        {
            if (mutex.WaitOne(0)) return new SingleInstance(mutex, wakeUp, owned: true);
        }
        catch (AbandonedMutexException)
        {
            return new SingleInstance(mutex, wakeUp, owned: true);
        }
        wakeUp.Set();
        wakeUp.Dispose();
        mutex.Dispose();
        return null;
    }

    /// <summary><paramref name="bringToFront"/> runs (on a pool thread) each time another start is attempted.</summary>
    public void OnSecondStart(Action bringToFront) =>
        _listening = ThreadPool.RegisterWaitForSingleObject(_wakeUp, (_, _) => bringToFront(), null, Timeout.Infinite, executeOnlyOnce: false);

    public void Dispose()
    {
        _listening?.Unregister(null);
        _wakeUp.Dispose();
        if (_owned)
        {
            _mutex.ReleaseMutex();
            _owned = false;
        }
        _mutex.Dispose();
    }
}
