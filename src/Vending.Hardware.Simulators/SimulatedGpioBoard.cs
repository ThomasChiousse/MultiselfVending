using System.Collections.Concurrent;
using Vending.Hardware.Abstractions.Gpio;

namespace Vending.Hardware.Simulators;

/// <summary>Pico stand-in: outputs are recorded, inputs are set from the panel (e.g. laundry machine busy).</summary>
public sealed class SimulatedGpioBoard(string name = "Simulated Pico") : IGpioBoard
{
    private readonly ConcurrentDictionary<int, bool> _outputs = new();
    private readonly ConcurrentDictionary<int, bool> _inputs = new();

    public string Name => name;
    public bool IsConnected { get; private set; }
    public event EventHandler<(int Pin, bool High)>? OutputChanged;

    public Task OpenAsync(CancellationToken cancellationToken = default) { IsConnected = true; return Task.CompletedTask; }

    public Task SetOutputAsync(int pin, bool high, CancellationToken cancellationToken = default)
    {
        _outputs[pin] = high;
        OutputChanged?.Invoke(this, (pin, high));
        return Task.CompletedTask;
    }

    public Task<bool?> ReadInputAsync(int pin, CancellationToken cancellationToken = default) =>
        Task.FromResult<bool?>(_inputs.GetValueOrDefault(pin));

    public async Task PulseAsync(int pin, TimeSpan duration, CancellationToken cancellationToken = default)
    {
        await SetOutputAsync(pin, true, cancellationToken).ConfigureAwait(false);
        _ = Task.Delay(duration, CancellationToken.None).ContinueWith(_ => SetOutputAsync(pin, false), TaskScheduler.Default);
    }

    public void SetInput(int pin, bool high) => _inputs[pin] = high;
    public bool OutputOf(int pin) => _outputs.GetValueOrDefault(pin);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
