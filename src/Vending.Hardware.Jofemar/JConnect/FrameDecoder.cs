namespace Vending.Hardware.Jofemar.JConnect;

public abstract record DecodeResult
{
    public sealed record Frame(JConnectFrame Value) : DecodeResult;

    /// <summary>Bad CRC or bad escape. <see cref="Id"/> is known when at least the id byte arrived, so we can NACK it.</summary>
    public sealed record Corrupt(byte? Id, string Reason) : DecodeResult;
}

/// <summary>
/// Streaming decoder fed with whatever bytes the port delivers (partial frames, several frames, noise).
/// Mirrors Jofemar's reference receiver: bytes outside a frame are ignored, and a lone C0 right after
/// a starting C0 is treated as a new start (back-to-back flags).
/// </summary>
public sealed class FrameDecoder
{
    private readonly List<byte> _buffer = new(JConnectFrame.MaxEncodedLength);
    private bool _inFrame;
    private bool _escape;

    public IReadOnlyList<DecodeResult> Feed(ReadOnlySpan<byte> bytes)
    {
        var results = new List<DecodeResult>();
        foreach (var b in bytes)
        {
            var result = Push(b);
            if (result is not null) results.Add(result);
        }
        return results;
    }

    private DecodeResult? Push(byte b)
    {
        if (!_inFrame)
        {
            if (b == JConnectFrame.Flag) Start();
            return null;
        }

        if (_escape)
        {
            _escape = false;
            if (b == JConnectFrame.EscFlag) return Append(JConnectFrame.Flag);
            if (b == JConnectFrame.EscEsc) return Append(JConnectFrame.Esc);
            return Fail("invalid escape sequence");
        }

        if (b == JConnectFrame.Esc) { _escape = true; return null; }

        if (b == JConnectFrame.Flag)
        {
            // Only the opening flag so far: this is a new opening flag, not an empty frame.
            if (_buffer.Count == 1) return null;
            return Complete();
        }

        return Append(b);
    }

    private void Start()
    {
        _buffer.Clear();
        _buffer.Add(JConnectFrame.Flag);
        _inFrame = true;
        _escape = false;
    }

    private DecodeResult.Corrupt? Append(byte b)
    {
        _buffer.Add(b);
        return _buffer.Count > JConnectFrame.MaxEncodedLength ? Fail("frame longer than 512 bytes") : null;
    }

    private DecodeResult.Corrupt Fail(string reason)
    {
        byte? id = _buffer.Count >= 3 ? _buffer[2] : null;
        _inFrame = false;
        _buffer.Clear();
        return new DecodeResult.Corrupt(id, reason);
    }

    private DecodeResult Complete()
    {
        _inFrame = false;
        var raw = _buffer.ToArray();
        _buffer.Clear();

        // flag + code + id + crc(2) at minimum
        if (raw.Length < 5) return new DecodeResult.Corrupt(raw.Length >= 3 ? raw[2] : null, "frame too short");

        var body = raw.AsSpan(0, raw.Length - 2);
        var received = (ushort)((raw[^2] << 8) | raw[^1]);
        if (Crc16.Compute(body) != received) return new DecodeResult.Corrupt(raw[2], "bad CRC");

        if (raw[1] is < (byte)FrameCode.Data or > (byte)FrameCode.Nack)
            return new DecodeResult.Corrupt(raw[2], $"unknown frame code 0x{raw[1]:X2}");

        return new DecodeResult.Frame(new JConnectFrame((FrameCode)raw[1], raw[2], raw.AsMemory(3, raw.Length - 5)));
    }
}
