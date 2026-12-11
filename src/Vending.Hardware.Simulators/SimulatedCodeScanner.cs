using Vending.Hardware.Abstractions.Scanning;

namespace Vending.Hardware.Simulators;

/// <summary>QR reader of the developer panel: <see cref="Scan"/> acts as if the code was shown to the reader.</summary>
public sealed class SimulatedCodeScanner : ICodeScanner
{
    public event EventHandler<string>? CodeScanned;

    public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public void Scan(string code)
    {
        if (!string.IsNullOrWhiteSpace(code)) CodeScanned?.Invoke(this, code.Trim());
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
