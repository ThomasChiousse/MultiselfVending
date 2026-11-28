using System.Threading.Channels;
using Vending.Hardware.Abstractions.Transport;
using Vending.Hardware.Jofemar.JConnect;

namespace Vending.Hardware.Jofemar.Tests;

/// <summary>In-memory stand-in for the serial port: the test plays the JSD.</summary>
internal sealed class FakeTransport : IByteTransport
{
    private readonly Channel<byte[]> _toLink = Channel.CreateUnbounded<byte[]>();
    private readonly Channel<byte[]> _fromLink = Channel.CreateUnbounded<byte[]>();
    private readonly FrameDecoder _jsdSideDecoder = new();
    private readonly Queue<DecodeResult> _decoded = new();
    private byte[]? _pendingChunk;
    private int _pendingOffset;

    public string Description => "fake";
    public bool IsOpen { get; private set; }

    public Task OpenAsync(CancellationToken cancellationToken = default) { IsOpen = true; return Task.CompletedTask; }

    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (_pendingChunk is null)
        {
            if (!await _toLink.Reader.WaitToReadAsync(cancellationToken)) return 0;
            _pendingChunk = await _toLink.Reader.ReadAsync(cancellationToken);
            _pendingOffset = 0;
        }
        var n = Math.Min(buffer.Length, _pendingChunk.Length - _pendingOffset);
        _pendingChunk.AsMemory(_pendingOffset, n).CopyTo(buffer);
        _pendingOffset += n;
        if (_pendingOffset == _pendingChunk.Length) _pendingChunk = null;
        return n;
    }

    public ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        _fromLink.Writer.TryWrite(data.ToArray());
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() { IsOpen = false; _toLink.Writer.TryComplete(); return ValueTask.CompletedTask; }

    /// <summary>The JSD sends raw bytes to us.</summary>
    public void JsdSends(byte[] bytes) => _toLink.Writer.TryWrite(bytes);

    public void JsdSends(JConnectFrame frame) => JsdSends(frame.Encode());

    /// <summary>Next frame our code wrote to the port, decoded the way the JSD would.</summary>
    public async Task<JConnectFrame> NextFrameFromLinkAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout ?? TimeSpan.FromSeconds(2));
        while (_decoded.Count == 0)
        {
            var chunk = await _fromLink.Reader.ReadAsync(cts.Token);
            foreach (var r in _jsdSideDecoder.Feed(chunk)) _decoded.Enqueue(r);
        }
        return _decoded.Dequeue() is DecodeResult.Frame f ? f.Value : throw new InvalidOperationException("Link wrote a corrupt frame.");
    }

    /// <summary>True when nothing else gets written within <paramref name="window"/>.</summary>
    public async Task<bool> NothingWrittenWithinAsync(TimeSpan window)
    {
        if (_decoded.Count > 0) return false;
        using var cts = new CancellationTokenSource(window);
        try { await _fromLink.Reader.WaitToReadAsync(cts.Token); return false; }
        catch (OperationCanceledException) { return true; }
    }
}
