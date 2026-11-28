using System.Globalization;
using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Vending.Hardware.Abstractions.Gpio;
using Vending.Hardware.Abstractions.Transport;

namespace Vending.Hardware.Pico;

public sealed class PicoOptions
{
    public TimeSpan ReplyTimeout { get; init; } = TimeSpan.FromSeconds(3);
}

/// <summary>
/// Raspberry Pi Pico 2 running the line-based firmware (v1 = current, v2 = firmware/main.py).
/// Commands are serialised; noise lines ("RECU: ...", "DEBUG ...") from v1 are skipped.
/// </summary>
public sealed partial class PicoGpioBoard : IGpioBoard
{
    private readonly IByteTransport _transport;
    private readonly PicoOptions _options;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Channel<string> _lines = Channel.CreateUnbounded<string>();
    private readonly CancellationTokenSource _stop = new();
    private Task? _readLoop;

    public PicoGpioBoard(IByteTransport transport, PicoOptions? options = null, ILogger<PicoGpioBoard>? logger = null)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _options = options ?? new PicoOptions();
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public string Name => $"Pico ({_transport.Description})";
    public bool IsConnected => _transport.IsOpen;

    /// <summary>1 for the original firmware, 2 when <c>VERSION</c> is understood.</summary>
    public int FirmwareVersion { get; private set; } = 1;

    public async Task OpenAsync(CancellationToken cancellationToken = default)
    {
        if (!_transport.IsOpen) await _transport.OpenAsync(cancellationToken).ConfigureAwait(false);
        _readLoop ??= Task.Run(() => ReadLoopAsync(_stop.Token), CancellationToken.None);

        var reply = await SendAsync("VERSION", l => l.StartsWith("VERSION ", StringComparison.Ordinal) || l == "Unknown command",
            cancellationToken).ConfigureAwait(false);
        FirmwareVersion = reply is not null && reply.StartsWith("VERSION ", StringComparison.Ordinal)
            && int.TryParse(reply.AsSpan(8), CultureInfo.InvariantCulture, out var v) ? v : 1;
        LogFirmware(FirmwareVersion);
    }

    public async Task SetOutputAsync(int pin, bool high, CancellationToken cancellationToken = default)
    {
        var cmd = (high ? "SET_HIGH_" : "SET_LOW_") + pin.ToString(CultureInfo.InvariantCulture);
        var reply = await SendAsync(cmd, l => l.StartsWith("OK_", StringComparison.Ordinal) || IsError(l), cancellationToken).ConfigureAwait(false);
        if (reply is null || IsError(reply)) throw new IOException($"Pico did not confirm {cmd}: {reply ?? "no reply"}");
    }

    public async Task<bool?> ReadInputAsync(int pin, CancellationToken cancellationToken = default)
    {
        var p = pin.ToString(CultureInfo.InvariantCulture);
        var prefix = $"value pin_in_{p}: ";
        var cmd = (FirmwareVersion >= 2 ? "READ_IN_" : "GET_VALUE_IN_") + p;
        var reply = await SendAsync(cmd, l => l.StartsWith(prefix, StringComparison.Ordinal) || IsError(l), cancellationToken).ConfigureAwait(false);
        if (reply is null || !reply.StartsWith(prefix, StringComparison.Ordinal)) return null;
        return reply.AsSpan(prefix.Length).Trim() switch { "1" => true, "0" => false, _ => null };
    }

    public async Task PulseAsync(int pin, TimeSpan duration, CancellationToken cancellationToken = default)
    {
        if (FirmwareVersion >= 2)
        {
            var cmd = string.Create(CultureInfo.InvariantCulture, $"PULSE_{pin}_{(long)duration.TotalMilliseconds}");
            var reply = await SendAsync(cmd, l => l.StartsWith("OK_PULSE_", StringComparison.Ordinal) || IsError(l), cancellationToken).ConfigureAwait(false);
            if (reply is null || IsError(reply)) throw new IOException($"Pico did not confirm {cmd}: {reply ?? "no reply"}");
            return;
        }

        // v1 firmware: the kiosk times the pulse. If the kiosk dies meanwhile the relay stays on — upgrade to v2.
        await SetOutputAsync(pin, true, cancellationToken).ConfigureAwait(false);
        try { await Task.Delay(duration, cancellationToken).ConfigureAwait(false); }
        finally { await SetOutputAsync(pin, false, CancellationToken.None).ConfigureAwait(false); }
    }

    private static bool IsError(string line) => line == "Unknown command" || line.StartsWith("ERR", StringComparison.Ordinal);

    /// <summary>Sends one command and returns the first line accepted by <paramref name="isReply"/>, or null on timeout.</summary>
    private async Task<string?> SendAsync(string command, Func<string, bool> isReply, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            while (_lines.Reader.TryRead(out var stale)) LogIgnored(stale);
            await _transport.WriteAsync(Encoding.ASCII.GetBytes(command + "\r\n"), ct).ConfigureAwait(false);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(_options.ReplyTimeout);
            try
            {
                while (true)
                {
                    var line = await _lines.Reader.ReadAsync(timeout.Token).ConfigureAwait(false);
                    if (isReply(line)) return line;
                    LogIgnored(line);
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                LogTimeout(command);
                return null;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task ReadLoopAsync(CancellationToken ct)
    {
        var buffer = new byte[256];
        var line = new StringBuilder();
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var n = await _transport.ReadAsync(buffer, ct).ConfigureAwait(false);
                if (n == 0) break;
                foreach (var ch in Encoding.UTF8.GetString(buffer, 0, n))
                {
                    if (ch == '\n')
                    {
                        var text = line.ToString().Trim();
                        line.Clear();
                        if (text.Length > 0) _lines.Writer.TryWrite(text);
                    }
                    else if (ch != '\r') line.Append(ch);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (IOException ex) { LogReadFailed(ex); }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        await _transport.DisposeAsync().ConfigureAwait(false);
        if (_readLoop is not null) await _readLoop.ConfigureAwait(false);
        _stop.Dispose();
        _gate.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Pico firmware v{Version}")]
    private partial void LogFirmware(int version);
    [LoggerMessage(Level = LogLevel.Trace, Message = "Pico line ignored: {Line}")]
    private partial void LogIgnored(string line);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Pico did not answer {Command}")]
    private partial void LogTimeout(string command);
    [LoggerMessage(Level = LogLevel.Error, Message = "Pico read loop stopped")]
    private partial void LogReadFailed(Exception ex);
}
