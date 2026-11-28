namespace Vending.Hardware.Abstractions.Gpio;

/// <summary>Digital I/O board (Raspberry Pi Pico 2 over USB serial) driving relays for microwaves and laundry machines.</summary>
public interface IGpioBoard : IAsyncDisposable
{
    string Name { get; }
    bool IsConnected { get; }

    Task OpenAsync(CancellationToken cancellationToken = default);

    Task SetOutputAsync(int pin, bool high, CancellationToken cancellationToken = default);

    /// <summary>Reads an input. Null when the board did not answer.</summary>
    Task<bool?> ReadInputAsync(int pin, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets the pin high for <paramref name="duration"/>, then low. When the firmware supports it the board times it itself,
    /// so the relay is released even if the kiosk crashes.
    /// </summary>
    Task PulseAsync(int pin, TimeSpan duration, CancellationToken cancellationToken = default);
}
