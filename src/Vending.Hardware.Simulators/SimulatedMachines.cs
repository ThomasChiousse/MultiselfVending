using System.Collections.Concurrent;
using System.Text.Json;
using Vending.Hardware.Abstractions.Machines;

namespace Vending.Hardware.Simulators;

/// <summary>
/// Machines stand-in: the simulator panel opens and closes doors. Setpoints and cooling are saved to a small
/// file (like the JSD keeps them), so restarting the kiosk shows the last values set.
/// </summary>
public sealed class SimulatedMachines : IMachineMonitor
{
    private sealed record Saved(int Machine, decimal Setpoint, bool CoolUnitOn);

    private readonly ConcurrentDictionary<int, MachineState> _states = new();
    private readonly string? _stateFile;
    private readonly object _fileLock = new();

    public SimulatedMachines(IEnumerable<int> machines, string? stateFile = null)
    {
        _stateFile = string.IsNullOrWhiteSpace(stateFile) ? null : stateFile;
        var saved = Load();
        foreach (var m in machines)
        {
            var s = saved.FirstOrDefault(x => x.Machine == m);
            _states[m] = new MachineState(m, true, false, true, s?.CoolUnitOn == false ? 12m : (s?.Setpoint ?? 4m) + 0.5m,
                s?.Setpoint ?? 4m, s?.CoolUnitOn ?? true);
        }
    }

    public IReadOnlyList<MachineState> Machines => _states.Values.OrderBy(s => s.Machine).ToList();

    public event EventHandler<MachineState>? StateChanged;

    public Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        foreach (var s in Machines) StateChanged?.Invoke(this, s);
        return Task.CompletedTask;
    }

    /// <summary>Tests: commands fail with this, as a JSD that does not answer would.</summary>
    public Exception? CommandFailure { get; set; }

    public Task SetTemperatureAsync(int machine, decimal setpoint, bool coolUnitOn, CancellationToken cancellationToken = default)
    {
        if (CommandFailure is { } failure) return Task.FromException(failure);
        var clamped = TemperatureLimits.Clamp(setpoint);
        Change(machine, s => s with { Setpoint = clamped, CoolUnitOn = coolUnitOn, Temperature = coolUnitOn ? clamped + 0.5m : 12m });
        Save();
        return Task.CompletedTask;
    }

    public void SetDoor(int machine, bool open) => Change(machine, s => s with { IsDoorOpen = open });

    private void Change(int machine, Func<MachineState, MachineState> change)
    {
        var updated = _states.AddOrUpdate(machine, m => change(new MachineState(m, true, false, true, 4.5m, 4m, true)), (_, old) => change(old));
        StateChanged?.Invoke(this, updated);
    }

    private List<Saved> Load()
    {
        if (_stateFile is null || !File.Exists(_stateFile)) return [];
        try { return JsonSerializer.Deserialize<List<Saved>>(File.ReadAllText(_stateFile)) ?? []; }
        catch (Exception ex) when (ex is IOException or JsonException) { return []; }
    }

    private void Save()
    {
        if (_stateFile is null) return;
        lock (_fileLock)
        {
            var data = Machines.Select(s => new Saved(s.Machine, s.Setpoint ?? 4m, s.CoolUnitOn ?? true)).ToList();
            File.WriteAllText(_stateFile, JsonSerializer.Serialize(data));
        }
    }
}
