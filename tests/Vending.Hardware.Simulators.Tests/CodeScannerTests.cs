using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.Time.Testing;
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

    [Fact]
    public void Keyboard_reader_ends_codes_with_enter_and_translates_a_qwerty_reader()
    {
        var clock = new FakeTimeProvider();
        var keyboard = new KeyboardCodeScanner(scannerIsQwerty: true, clock) { Enabled = true };
        var codes = new List<string>();
        keyboard.CodeScanned += (_, c) => codes.Add(c);

        foreach (var c in "QB&é\"'") keyboard.Feed(c.ToString()); // what an AZERTY Windows types for "AB1234"
        Assert.Empty(codes);
        keyboard.Feed("\r");
        Assert.Equal(["AB1234"], codes);
    }

    [Fact]
    public void Keyboard_reader_without_suffix_ends_the_code_after_a_short_pause()
    {
        var clock = new FakeTimeProvider();
        var keyboard = new KeyboardCodeScanner(scannerIsQwerty: false, clock) { Enabled = true };
        var codes = new List<string>();
        keyboard.CodeScanned += (_, c) => codes.Add(c);
        keyboard.Feed("XY987");
        clock.Advance(TimeSpan.FromMilliseconds(400));
        Assert.Equal(["XY987"], codes);
    }

    [Fact]
    public async Task Serial_port_that_cannot_open_falls_back_to_the_keyboard_reader_without_retrying()
    {
        var attempts = 0;
        var serial = new LineCodeScanner(() => { attempts++; throw new IOException("COM9 does not exist"); },
            TimeSpan.FromMilliseconds(10), giveUpIfFirstOpenFails: true);
        var keyboard = new KeyboardCodeScanner(scannerIsQwerty: false);
        await using var scanner = new SerialOrKeyboardScanner(serial, keyboard);
        var codes = new List<string>();
        scanner.CodeScanned += (_, c) => codes.Add(c);

        await scanner.StartAsync();
        Assert.Equal("keyboard", scanner.ActiveMode);
        keyboard.Feed("DEMO1\r");
        Assert.Equal(["DEMO1"], codes);
        await Task.Delay(100);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task Serial_port_that_opens_is_used_and_the_keyboard_is_ignored()
    {
        var pipe = new Pipe();
        var keyboard = new KeyboardCodeScanner(scannerIsQwerty: false);
        await using var scanner = new SerialOrKeyboardScanner(new LineCodeScanner(() => pipe, giveUpIfFirstOpenFails: true), keyboard);
        await scanner.StartAsync();
        Assert.Equal("serial", scanner.ActiveMode);
        Assert.False(keyboard.Enabled);
    }
}
