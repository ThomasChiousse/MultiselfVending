using System.Collections.Concurrent;
using Vending.Hardware.Abstractions.Machines;

namespace Vending.Hardware.Simulators;

/// <summary>Machines stand-in: the simulator panel opens and closes doors.</summary>
public sealed class SimulatedMachines : IMachineMonitor
{
    private readonly ConcurrentDictionary<int, MachineState> _states = new();

    public SimulatedMachines(IEnumerable<int> machines)
    {
        foreach (var m in machines) _states[m] = new MachineState(m, true, false, true, 4.5m, 4m, true);
    }

    public IReadOnlyList<MachineState> Machines => _states.Values.OrderBy(s => s.Machine).ToList();

    public event EventHandler<MachineState>? StateChanged;

    public Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        foreach (var s in Machines) StateChanged?.Invoke(this, s);
        return Task.CompletedTask;
    }

    public Task SetTemperatureAsync(int machine, decimal setpoint, bool coolUnitOn, CancellationToken cancellationToken = default)
    {
        Change(machine, s => s with { Setpoint = setpoint, CoolUnitOn = coolUnitOn });
        return Task.CompletedTask;
    }

    public void SetDoor(int machine, bool open) => Change(machine, s => s with { IsDoorOpen = open });

    private void Change(int machine, Func<MachineState, MachineState> change)
    {
        var updated = _states.AddOrUpdate(machine, m => change(new MachineState(m, true, false, true, 4.5m, 4m, true)), (_, old) => change(old));
        StateChanged?.Invoke(this, updated);
    }
}
