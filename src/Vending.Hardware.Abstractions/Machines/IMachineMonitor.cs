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

/// <summary>Setpoints the Vision ES-Plus V8 accepts.</summary>
public static class TemperatureLimits
{
    /// <summary>Lowest temperature an ES-Plus V8 supports.</summary>
    public const decimal Min = 2m;
    public const decimal Max = 20m;

    public static decimal Clamp(decimal setpoint) => Math.Clamp(setpoint, Min, Max);
}

/// <summary>
/// Doors, connection and temperature of the machines; used by the manager screen.
/// The JSD is the reference for setpoints: the kiosk reads them at start-up and only changes them on request.
/// </summary>
public interface IMachineMonitor
{
    IReadOnlyList<MachineState> Machines { get; }

    /// <summary>Raised (on a background thread) whenever a machine reports something new.</summary>
    event EventHandler<MachineState>? StateChanged;

    /// <summary>Asks every machine for its status and temperature (answers arrive through <see cref="StateChanged"/>).</summary>
    Task RefreshAsync(CancellationToken cancellationToken = default);

    Task SetTemperatureAsync(int machine, decimal setpoint, bool coolUnitOn, CancellationToken cancellationToken = default);
}
