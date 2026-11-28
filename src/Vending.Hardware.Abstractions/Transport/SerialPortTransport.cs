using System.IO.Ports;

namespace Vending.Hardware.Abstractions.Transport;

/// <summary>Serial port transport (8N1, no handshake). J-Connect uses 9600 baud, the Pico 115200.</summary>
public sealed class SerialPortTransport(string portName, int baudRate = 9600) : IByteTransport
{
    private readonly SerialPort _port = new(portName, baudRate, Parity.None, 8, StopBits.One) { Handshake = Handshake.None };

    public string Description => $"{portName} @ {baudRate}";
    public bool IsOpen => _port.IsOpen;

    public Task OpenAsync(CancellationToken cancellationToken = default)
    {
        _port.Open();
        _port.DiscardInBuffer();
        return Task.CompletedTask;
    }

    // BaseStream gives real async reads, instead of the DataReceived event the old code relied on.
    public ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        _port.BaseStream.ReadAsync(buffer, cancellationToken);

    public ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default) =>
        _port.BaseStream.WriteAsync(data, cancellationToken);

    public ValueTask DisposeAsync()
    {
        _port.Dispose();
        return ValueTask.CompletedTask;
    }
}
