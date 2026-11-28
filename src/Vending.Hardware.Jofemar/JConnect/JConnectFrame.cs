namespace Vending.Hardware.Jofemar.JConnect;

public enum FrameCode : byte
{
    Data = 0x01,
    Ack = 0x02,
    Nack = 0x03,
}

/// <summary>A transport-level frame: <c>C0 | code | id | data | CRC hi | CRC lo | C0</c>, with C0/DB escaped.</summary>
public sealed record JConnectFrame(FrameCode Code, byte Id, ReadOnlyMemory<byte> Data)
{
    public const byte Flag = 0xC0;
    public const byte Esc = 0xDB;
    public const byte EscFlag = 0xDC;
    public const byte EscEsc = 0xDD;

    /// <summary>The JSD reception buffer is 512 bytes, escape bytes included.</summary>
    public const int MaxEncodedLength = 512;

    public static JConnectFrame Ack(byte id) => new(FrameCode.Ack, id, ReadOnlyMemory<byte>.Empty);
    public static JConnectFrame Nack(byte id) => new(FrameCode.Nack, id, ReadOnlyMemory<byte>.Empty);

    public byte[] Encode()
    {
        var raw = new byte[3 + Data.Length];
        raw[0] = Flag;
        raw[1] = (byte)Code;
        raw[2] = Id;
        Data.Span.CopyTo(raw.AsSpan(3));
        var crc = Crc16.Compute(raw);

        var output = new List<byte>(raw.Length + 8) { Flag };
        foreach (var b in raw.AsSpan(1)) AppendEscaped(output, b);
        AppendEscaped(output, (byte)(crc >> 8));
        AppendEscaped(output, (byte)crc);
        output.Add(Flag);

        if (output.Count > MaxEncodedLength)
            throw new InvalidOperationException($"Encoded frame is {output.Count} bytes; the JSD accepts at most {MaxEncodedLength}.");
        return [.. output];
    }

    private static void AppendEscaped(List<byte> output, byte b)
    {
        switch (b)
        {
            case Flag: output.Add(Esc); output.Add(EscFlag); break;
            case Esc: output.Add(Esc); output.Add(EscEsc); break;
            default: output.Add(b); break;
        }
    }
}
