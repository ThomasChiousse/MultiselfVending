using System.Text;
using System.Threading.Channels;
using Vending.Hardware.Abstractions.Transport;

namespace Vending.Hardware.Pico.Tests;

/// <summary>Simulates a Pico running v1 (original, noisy) or v2 firmware.</summary>
internal sealed class FakePico(int version) : IByteTransport
{
    private readonly Channel<byte[]> _out = Channel.CreateUnbounded<byte[]>();
    private readonly StringBuilder _in = new();
    public Dictionary<int, int> Inputs { get; } = [];
    public Dictionary<int, int> Outputs { get; } = [];
    public List<string> Commands { get; } = [];
    public bool RejectSetCommands { get; init; }
    public bool Silent { get; init; }

    public string Description => $"fake v{version}";
    public bool IsOpen { get; private set; }
    public Task OpenAsync(CancellationToken cancellationToken = default) { IsOpen = true; return Task.CompletedTask; }

    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var chunk = await _out.Reader.ReadAsync(cancellationToken);
        chunk.CopyTo(buffer);
        return chunk.Length;
    }

    public ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        _in.Append(Encoding.ASCII.GetString(data.Span));
        var text = _in.ToString();
        int idx;
        while ((idx = text.IndexOf('\n', StringComparison.Ordinal)) >= 0)
        {
            Handle(text[..idx].Trim());
            text = text[(idx + 1)..];
        }
        _in.Clear().Append(text);
        return ValueTask.CompletedTask;
    }

    private static int Num(string s) => int.Parse(s, System.Globalization.CultureInfo.InvariantCulture);

    private void Reply(string line) => _out.Writer.TryWrite(Encoding.ASCII.GetBytes(line + "\r\n"));

    private void Handle(string cmd)
    {
        Commands.Add(cmd);
        if (Silent) return;
        if (RejectSetCommands && cmd.StartsWith("SET_", StringComparison.Ordinal)) { Reply("Unknown command"); return; }
        if (version == 1) Reply($"RECU: '{cmd}'");
        if (cmd.StartsWith("SET_HIGH_", StringComparison.Ordinal))
        {
            Outputs[Num(cmd[9..])] = 1;
            if (version == 1) Reply("DEBUG après value(1): 1");
            Reply($"OK_'{cmd}'");
        }
        else if (cmd.StartsWith("SET_LOW_", StringComparison.Ordinal)) { Outputs[Num(cmd[8..])] = 0; Reply($"OK_'{cmd}'"); }
        else if (cmd.StartsWith("GET_VALUE_IN_", StringComparison.Ordinal) || (version == 2 && cmd.StartsWith("READ_IN_", StringComparison.Ordinal)))
        {
            var pin = cmd.Split('_')[^1];
            Reply($"value pin_in_{pin}: {Inputs.GetValueOrDefault(Num(pin))}");
        }
        else if (version == 2 && cmd == "VERSION") Reply("VERSION 2");
        else if (version == 2 && cmd.StartsWith("PULSE_", StringComparison.Ordinal)) Reply($"OK_PULSE_{cmd.Split('_')[1]}");
        else Reply("Unknown command");
    }

    public ValueTask DisposeAsync() { IsOpen = false; _out.Writer.TryComplete(); return ValueTask.CompletedTask; }
}

public class PicoGpioBoardTests
{
    [Fact]
    public async Task Detects_v1_and_reads_through_the_echo_noise()
    {
        var pico = new FakePico(1);
        pico.Inputs[4] = 1;
        await using var board = new PicoGpioBoard(pico);
        await board.OpenAsync();

        Assert.Equal(1, board.FirmwareVersion);
        Assert.True(await board.ReadInputAsync(4));
        Assert.False(await board.ReadInputAsync(5));
        Assert.Contains("GET_VALUE_IN_4", pico.Commands);
    }

    [Fact]
    public async Task V1_pulse_is_timed_by_the_kiosk()
    {
        var pico = new FakePico(1);
        await using var board = new PicoGpioBoard(pico);
        await board.OpenAsync();

        await board.PulseAsync(7, TimeSpan.FromMilliseconds(50));
        Assert.Equal(["VERSION", "SET_HIGH_7", "SET_LOW_7"], pico.Commands);
        Assert.Equal(0, pico.Outputs[7]);
    }

    [Fact]
    public async Task V2_uses_non_driving_reads_and_board_timed_pulses()
    {
        var pico = new FakePico(2);
        pico.Inputs[2] = 1;
        await using var board = new PicoGpioBoard(pico);
        await board.OpenAsync();

        Assert.Equal(2, board.FirmwareVersion);
        Assert.True(await board.ReadInputAsync(2));
        await board.PulseAsync(9, TimeSpan.FromSeconds(90));
        Assert.Equal(["VERSION", "READ_IN_2", "PULSE_9_90000"], pico.Commands);
    }

    [Fact]
    public async Task Command_rejected_by_the_board_throws()
    {
        var pico = new FakePico(1) { RejectSetCommands = true };
        await using var board = new PicoGpioBoard(pico);
        await board.OpenAsync();
        await Assert.ThrowsAsync<IOException>(() => board.SetOutputAsync(3, true));
    }

    [Fact]
    public async Task Silent_board_read_returns_null()
    {
        var pico = new FakePico(1) { Silent = true };
        await using var board = new PicoGpioBoard(pico, new PicoOptions { ReplyTimeout = TimeSpan.FromMilliseconds(100) });
        await board.OpenAsync();
        Assert.Null(await board.ReadInputAsync(1));
    }
}
