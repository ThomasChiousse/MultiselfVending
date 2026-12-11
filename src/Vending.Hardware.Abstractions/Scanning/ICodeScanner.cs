namespace Vending.Hardware.Abstractions.Scanning;

/// <summary>A QR / barcode reader: raises <see cref="CodeScanned"/> with each code read (any thread).</summary>
public interface ICodeScanner : IAsyncDisposable
{
    event EventHandler<string>? CodeScanned;

    /// <summary>Starts listening. Never throws: a reader that cannot be opened is retried in the background.</summary>
    Task StartAsync(CancellationToken cancellationToken = default);
}
