using Vending.Domain.Stock;
using Vending.Hardware.Jofemar.JConnect;

namespace Vending.Hardware.Jofemar.Vision;

/// <summary>Elevator adjustment sent with op. 155 (ES-Plus only).</summary>
public sealed record ElevatorSettings(bool Upper = false, int AdjustMilliseconds = 0);

/// <summary>
/// Typed access to J-Connect application 402 (Vision machines). Commands complete when the JSD ACKs them;
/// answers arrive through <see cref="EventReceived"/> (or <see cref="WaitForAsync{T}"/> for request/response use).
/// </summary>
public sealed class VisionClient(JConnectLink link)
{
    private const ushort App = JConnectApplications.Vision;

    public event EventHandler<VisionEvent>? EventReceived;

    /// <summary>Messages for other applications (licensing 600...), passed through untouched.</summary>
    public event EventHandler<AppMessage>? OtherApplicationMessage;

    /// <summary>Pumps messages from the link until cancelled. Run once, in the background.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await foreach (var message in link.Incoming.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            if (message.Application == App) EventReceived?.Invoke(this, VisionCodec.Decode(message));
            else OtherApplicationMessage?.Invoke(this, message);
        }
    }

    /// <summary>Waits for the first event of type <typeparamref name="T"/> matching <paramref name="match"/>.
    /// Subscribe before sending the request: call this, then send, then await the task.</summary>
    public Task<T> WaitForAsync<T>(Func<T, bool> match, TimeSpan timeout, CancellationToken cancellationToken = default)
        where T : VisionEvent
    {
        ArgumentNullException.ThrowIfNull(match);
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Handler(object? _, VisionEvent e)
        {
            if (e is T typed && match(typed)) tcs.TrySetResult(typed);
        }
        EventReceived += Handler;
        return Await();

        async Task<T> Await()
        {
            try { return await tcs.Task.WaitAsync(timeout, cancellationToken).ConfigureAwait(false); }
            finally { EventReceived -= Handler; }
        }
    }

    private Task Send(ushort opcode, params object[] data) => link.SendAsync(AppMessage.Csv(App, opcode, data));

    public Task RequestMachineStatusAsync(int machine) => Send(100, machine);
    public Task RequestChannelStatusAsync(ChannelAddress a) => Send(101, a.Machine, a.Tray, a.Channel);
    public Task RequestMachineIdentificationAsync(int machine) => Send(105, machine);
    public Task RequestTemperatureAsync(int machine) => Send(106, machine);

    public Task SetTemperatureAsync(int machine, decimal celsius, bool coolUnitOn) =>
        Send(106, machine, VisionCodec.FormatTemperature(celsius), coolUnitOn ? 1 : 0);

    /// <param name="collectionMinutes">Elevator wait in collection position, 1–10 min.</param>
    /// <param name="betweenDispensesSeconds">Wait after a product falls into the elevator, 0–65 s (0 unless doing step-by-step multi-dispense).</param>
    /// <param name="afterGroupCollectionSeconds">Pause between a collection and the next dispense (default 10 s).</param>
    public Task SetWaitTimingsAsync(int collectionMinutes, int betweenDispensesSeconds, int afterGroupCollectionSeconds) =>
        Send(107, collectionMinutes, betweenDispensesSeconds, afterGroupCollectionSeconds);

    public Task ResetSoldOutChannelsAsync(int machine) => Send(108, machine);
    public Task RequestFirmwareVersionAsync() => Send(110);
    public Task RequestFaultsAsync(int machine, bool active = true) => Send(111, machine, active ? 0 : 1);
    public Task RequestDispenseQueueAsync() => Send(112, 0);

    /// <summary>Drops queued dispenses that have not started yet. Ones already started cannot be stopped.</summary>
    public Task RemovePendingDispensesAsync() => Send(112, 1);

    public Task RequestActiveFaultsAsync(int machine) => Send(115, machine);

    /// <summary>Enables data 4 of op. 204 (detailed failure reasons). Sent at start-up.</summary>
    public Task EnableExtendedDispenseStatusAsync(bool enabled = true) => Send(116, enabled ? 1 : 0);

    /// <summary>Op. 155: one dispense from one channel, with heavy flag and elevator settings (ES-Plus).</summary>
    /// <param name="speed">0–9 continuous, 10–19 pulses, 20 = auto-adjust on V8.</param>
    /// <param name="postDispenseTenths">Channel keeps running this long (tenths of a second) after detection.</param>
    public Task DispenseFromChannelAsync(string token, ChannelAddress a, int speed, int postDispenseTenths,
        bool heavyOrFragile, ElevatorSettings? elevator = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        if (token.Length > 5) throw new ArgumentException("Tokens are at most 5 characters.", nameof(token));
        ArgumentOutOfRangeException.ThrowIfLessThan(speed, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(speed, 21);
        elevator ??= new ElevatorSettings();
        return Send(155, token, a.Machine, a.Tray, a.Channel, speed, postDispenseTenths,
            heavyOrFragile ? 1 : 0, elevator.Upper ? 1 : 0, elevator.AdjustMilliseconds);
    }

    /// <summary>Asks the JSD to re-send op. 204 for a token (e.g. after a reconnection).</summary>
    public Task RequestDispenseStatusAsync(string token) => Send(155, token);

    public Task SetLightAsync(int machine, bool on) => Send(152, machine, on ? 1 : 0);

    /// <summary>Fault reset + self test. Jofemar warns this can make things worse while the machine is recovering on its own.</summary>
    public Task ResetFaultsAsync(int machine) => Send(153, machine);

    /// <summary>Sends the elevator to the collection position (ES-Plus) — the old "OuvrirBac".</summary>
    public Task RunCollectionCycleAsync(int machine) => Send(154, machine);

    /// <summary>Full JSD reset regardless of what the machines are doing. Maintenance use only.</summary>
    public Task ResetJsdAsync() => Send(156);
}
