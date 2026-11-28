namespace Vending.Hardware.Abstractions.Machines;

/// <summary>Last known state of one dispensing machine (0–3 behind the JSD).</summary>
public sealed record MachineState(
    int Machine,
    bool IsConnected,
    bool IsDoorOpen,
    bool InService,
    decimal? Temperature,
    decimal? Setpoint,
    bool? CoolUnitOn);

/// <summary>Doors, connection and temperature of the machines; used by the manager screen.</summary>
public interface IMachineMonitor
{
    IReadOnlyList<MachineState> Machines { get; }

    /// <summary>Raised (on a background thread) whenever a machine reports something new.</summary>
    event EventHandler<MachineState>? StateChanged;

    /// <summary>Asks every machine for its status and temperature (answers arrive through <see cref="StateChanged"/>).</summary>
    Task RefreshAsync(CancellationToken cancellationToken = default);

    Task SetTemperatureAsync(int machine, decimal setpoint, bool coolUnitOn, CancellationToken cancellationToken = default);
}
