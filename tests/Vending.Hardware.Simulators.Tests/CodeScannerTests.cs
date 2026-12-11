using System.Text;
using System.Threading.Channels;
using Vending.Hardware.Abstractions.Scanning;
using Vending.Hardware.Abstractions.Transport;

namespace Vending.Hardware.Simulators.Tests;

public class CodeScannerTests
{
    private sealed class Pipe : IByteTransport
    {
        public Channel<byte[]> Incoming { get; } = Channel.CreateUnbounded<byte[]>();
        public string Description => "pipe";
        public bool IsOpen => true;
        public Task OpenAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var chunk = await Incoming.Reader.ReadAsync(cancellationToken);
            chunk.CopyTo(buffer);
            return chunk.Length;
        }

        public ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Codes_are_cut_at_line_ends_even_when_split_across_reads()
    {
        var pipe = new Pipe();
        await using var scanner = new LineCodeScanner(() => pipe);
        var codes = Channel.CreateUnbounded<string>();
        scanner.CodeScanned += (_, c) => codes.Writer.TryWrite(c);
        await scanner.StartAsync();

        await pipe.Incoming.Writer.WriteAsync(Encoding.ASCII.GetBytes("AB12"));
        await pipe.Incoming.Writer.WriteAsync(Encoding.ASCII.GetBytes("34\r\n\r\nZZ9\n"));

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        Assert.Equal("AB1234", await codes.Reader.ReadAsync(timeout.Token));
        Assert.Equal("ZZ9", await codes.Reader.ReadAsync(timeout.Token));
    }
}
