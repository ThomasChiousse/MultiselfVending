using System.Collections.Concurrent;
using Vending.Hardware.Abstractions.Machines;

namespace Vending.Hardware.Jofemar.Vision;

/// <summary>
/// Machine states from the JSD: op. 201 (status, door, temperature) and op. 208 (temperatures), which the JSD
/// also sends by itself on every change — a door opening is reported without being asked.
/// </summary>
public sealed class JofemarMachineMonitor : IMachineMonitor
{
    private readonly VisionClient _client;
    private readonly ConcurrentDictionary<int, MachineState> _states = new();

    public JofemarMachineMonitor(VisionClient client, IEnumerable<int> machines)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        foreach (var m in machines) _states[m] = new MachineState(m, false, false, false, null, null, null);
        _client.EventReceived += OnEvent;
    }

    public IReadOnlyList<MachineState> Machines => _states.Values.OrderBy(s => s.Machine).ToList();

    public event EventHandler<MachineState>? StateChanged;

    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        foreach (var m in _states.Keys)
        {
            await _client.RequestMachineStatusAsync(m).ConfigureAwait(false);
            await _client.RequestTemperatureAsync(m).ConfigureAwait(false);
        }
    }

    /// <summary>Op. 106 "machine,+04.0,1"; the JSD answers with op. 208, which updates <see cref="Machines"/>.</summary>
    public Task SetTemperatureAsync(int machine, decimal setpoint, bool coolUnitOn, CancellationToken cancellationToken = default) =>
        _client.SetTemperatureAsync(machine, TemperatureLimits.Clamp(setpoint), coolUnitOn);

    private void OnEvent(object? sender, VisionEvent e)
    {
        switch (e)
        {
            case MachineStatusReport s:
                Update(s.Machine, old => old with
                {
                    IsConnected = s.IsConnected,
                    IsDoorOpen = !s.DoorClosed,
                    InService = s.InService,
                    Temperature = s.Temperature ?? old.Temperature,
                });
                break;
            case MachineTemperatureReport t:
                Update(t.Machine, old => old with
                {
                    Temperature = t.Product ?? old.Temperature,
                    Setpoint = t.Setpoint ?? old.Setpoint,
                    CoolUnitOn = t.CoolUnitOn ?? old.CoolUnitOn,
                });
                break;
        }
    }

    private void Update(int machine, Func<MachineState, MachineState> change)
    {
        var updated = _states.AddOrUpdate(machine,
            m => change(new MachineState(m, false, false, false, null, null, null)),
            (_, old) => change(old));
        StateChanged?.Invoke(this, updated);
    }
}
