namespace Vending.Hardware.Abstractions.Transport;

/// <summary>
/// A raw full-duplex byte pipe: a serial port, a TCP socket, or an in-memory fake for tests.
/// Protocol drivers are written against this, never against <c>SerialPort</c> directly.
/// </summary>
public interface IByteTransport : IAsyncDisposable
{
    string Description { get; }
    bool IsOpen { get; }
    Task OpenAsync(CancellationToken cancellationToken = default);

    /// <summary>Reads at least one byte (blocks until data arrives). Returns 0 when the transport is closed.</summary>
    ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default);

    ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default);
}
