using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Vending.Hardware.Abstractions.Transport;

namespace Vending.Hardware.Jofemar.JConnect;

public sealed class JConnectLinkOptions
{
    /// <summary>Spec: 500 ms.</summary>
    public TimeSpan AckTimeout { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Spec: a frame is sent at most 3 times.</summary>
    public int MaxAttempts { get; init; } = 3;
}

public sealed class JConnectNotAcknowledgedException(AppMessage message, int attempts)
    : Exception($"JSD did not acknowledge {message} after {attempts} attempts.")
{
    public AppMessage AppMessage { get; } = message;
}

/// <summary>
/// J-Connect RS232 transport layer (SP208M10N000EN): one data frame in flight at a time, ACK within 500 ms,
/// 3 attempts, NACK on corrupt input, and duplicate suppression when the JSD resends a frame whose ACK it missed.
/// Thread-safe: any number of callers may <see cref="SendAsync"/> concurrently; frames are serialised.
/// </summary>
public sealed partial class JConnectLink : IAsyncDisposable
{
    private readonly IByteTransport _transport;
    private readonly JConnectLinkOptions _options;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _sendGate = new(1, 1);
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly Channel<AppMessage> _incoming = Channel.CreateUnbounded<AppMessage>(new() { SingleReader = false });
    private readonly FrameDecoder _decoder = new();
    private readonly CancellationTokenSource _stop = new();

    private Task? _readLoop;
    private byte _nextId = 1;
    private int _lastReceivedId = -1;
    private PendingFrame? _pending;
    private long _lastByteTimestamp; // Stopwatch timestamp of the last byte from the JSD, 0 = none yet

    public JConnectLink(IByteTransport transport, JConnectLinkOptions? options = null, ILogger<JConnectLink>? logger = null)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _options = options ?? new JConnectLinkOptions();
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    /// <summary>Application messages received from the JSD, in arrival order.</summary>
    public ChannelReader<AppMessage> Incoming => _incoming.Reader;

    /// <summary>Raised when the read loop stops because the transport failed or closed.</summary>
    public event EventHandler<Exception?>? Faulted;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_readLoop is not null) return;
        if (!_transport.IsOpen) await _transport.OpenAsync(cancellationToken).ConfigureAwait(false);
        _readLoop = Task.Run(() => ReadLoopAsync(_stop.Token), CancellationToken.None);
    }

    /// <summary>Sends a message and completes once the JSD acknowledged it (not when it answered).</summary>
    public async Task SendAsync(AppMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        await _sendGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var id = _nextId++;
            var bytes = new JConnectFrame(FrameCode.Data, id, message.Encode()).Encode();

            for (var attempt = 1; attempt <= _options.MaxAttempts; attempt++)
            {
                var pending = new PendingFrame(id);
                Volatile.Write(ref _pending, pending);
                LogSending(message, id, attempt);
                await WriteAsync(bytes, cancellationToken).ConfigureAwait(false);

                var winner = await Task.WhenAny(pending.Reply.Task, Task.Delay(_options.AckTimeout, cancellationToken)).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (winner == pending.Reply.Task)
                {
                    if (pending.Reply.Task.Result == FrameCode.Ack) return;
                    LogNack(id, attempt);
                }
                else
                {
                    var last = Volatile.Read(ref _lastByteTimestamp);
                    var silence = last == 0 ? "never" : $"{System.Diagnostics.Stopwatch.GetElapsedTime(last).TotalSeconds:0.0} s ago";
                    var readLoop = _readLoop is { IsCompleted: false } ? "running" : "STOPPED";
                    LogAckTimeout(id, attempt, message, Convert.ToHexString(bytes), silence, readLoop);
                }
            }
            throw new JConnectNotAcknowledgedException(message, _options.MaxAttempts);
        }
        finally
        {
            Volatile.Write(ref _pending, null);
            _sendGate.Release();
        }
    }

    private async Task ReadLoopAsync(CancellationToken ct)
    {
        var buffer = new byte[JConnectFrame.MaxEncodedLength];
        Exception? failure = null;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var read = await _transport.ReadAsync(buffer, ct).ConfigureAwait(false);
                if (read == 0) break;
                Volatile.Write(ref _lastByteTimestamp, System.Diagnostics.Stopwatch.GetTimestamp());
                foreach (var result in _decoder.Feed(buffer.AsSpan(0, read)))
                    await HandleAsync(result, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
#pragma warning disable CA1031 // The loop must report any transport failure instead of crashing the process.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            failure = ex;
            LogReadLoopFailed(ex);
        }

        if (!ct.IsCancellationRequested) Faulted?.Invoke(this, failure);
    }

    private async Task HandleAsync(DecodeResult result, CancellationToken ct)
    {
        switch (result)
        {
            case DecodeResult.Corrupt corrupt:
                LogCorrupt(corrupt.Reason, corrupt.Id);
                if (corrupt.Id is { } badId) await WriteAsync(JConnectFrame.Nack(badId).Encode(), ct).ConfigureAwait(false);
                break;

            case DecodeResult.Frame { Value.Code: FrameCode.Ack or FrameCode.Nack } reply:
                var pending = Volatile.Read(ref _pending);
                if (pending?.Id == reply.Value.Id) pending.Reply.TrySetResult(reply.Value.Code);
                else LogUnexpectedReply(reply.Value.Code, reply.Value.Id);
                break;

            case DecodeResult.Frame { Value.Code: FrameCode.Data } data:
                // Always ACK, even duplicates: a duplicate means our previous ACK got lost.
                await WriteAsync(JConnectFrame.Ack(data.Value.Id).Encode(), ct).ConfigureAwait(false);
                if (data.Value.Id == _lastReceivedId)
                {
                    LogDuplicate(data.Value.Id);
                    break;
                }
                _lastReceivedId = data.Value.Id;
                if (AppMessage.TryDecode(data.Value.Data, out var message))
                    _incoming.Writer.TryWrite(message!);
                else
                    LogBadAppMessage(data.Value.Id);
                break;
        }
    }

    private async Task WriteAsync(byte[] bytes, CancellationToken ct)
    {
        await _writeGate.WaitAsync(ct).ConfigureAwait(false);
        try { await _transport.WriteAsync(bytes, ct).ConfigureAwait(false); }
        finally { _writeGate.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        await _transport.DisposeAsync().ConfigureAwait(false);
        if (_readLoop is not null)
        {
            try { await _readLoop.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
        _incoming.Writer.TryComplete();
        _stop.Dispose();
        _sendGate.Dispose();
        _writeGate.Dispose();
    }

    private sealed class PendingFrame(byte id)
    {
        public byte Id { get; } = id;
        public TaskCompletionSource<FrameCode> Reply { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "JSD ← {Message} (frame {Id}, attempt {Attempt})")]
    private partial void LogSending(AppMessage message, byte id, int attempt);

    [LoggerMessage(Level = LogLevel.Warning, Message = "JSD NACKed frame {Id} (attempt {Attempt})")]
    private partial void LogNack(byte id, int attempt);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No ACK from JSD for frame {Id} (attempt {Attempt}): {Message}, bytes {Hex}; " +
        "last byte from JSD {Silence}, read loop {ReadLoop}")]
    private partial void LogAckTimeout(byte id, int attempt, AppMessage message, string hex, string silence, string readLoop);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Corrupt frame from JSD ({Reason}, id {Id})")]
    private partial void LogCorrupt(string reason, byte? id);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Ignored {Code} for frame {Id}: not the frame in flight")]
    private partial void LogUnexpectedReply(FrameCode code, byte id);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Duplicate frame {Id} from JSD re-acknowledged and dropped")]
    private partial void LogDuplicate(byte id);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Frame {Id} from JSD has an invalid application header")]
    private partial void LogBadAppMessage(byte id);

    [LoggerMessage(Level = LogLevel.Error, Message = "JSD read loop stopped")]
    private partial void LogReadLoopFailed(Exception ex);
}
