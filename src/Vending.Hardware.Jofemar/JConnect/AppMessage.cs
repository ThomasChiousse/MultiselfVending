using System.Buffers.Binary;
using System.Text;

namespace Vending.Hardware.Jofemar.JConnect;

/// <summary>J-Connect application numbers. Note: licensing is 600 = 0x258 (the old code had 0x256 in its enum).</summary>
public static class JConnectApplications
{
    public const ushort Vision = 402;
    public const ushort Licensing = 600;
}

/// <summary>
/// Application-level message (SP132N001EN): <c>length(2, LE, includes itself) | app(2, LE) | opcode(2, LE) | data</c>.
/// Vision and licensing data is ASCII, comma separated.
/// </summary>
public sealed record AppMessage(ushort Application, ushort Opcode, ReadOnlyMemory<byte> Payload)
{
    public const int HeaderLength = 6;

    public static AppMessage Csv(ushort application, ushort opcode, params object[] fields) =>
        new(application, opcode, Encoding.ASCII.GetBytes(string.Join(',', fields.Select(f => Convert.ToString(f, System.Globalization.CultureInfo.InvariantCulture)))));

    public string PayloadText => Encoding.ASCII.GetString(Payload.Span);

    /// <summary>Comma separated fields of the payload. An empty payload has no fields.</summary>
    public IReadOnlyList<string> Fields => Payload.IsEmpty ? [] : PayloadText.Split(',');

    public byte[] Encode()
    {
        var bytes = new byte[HeaderLength + Payload.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, (ushort)bytes.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(2), Application);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), Opcode);
        Payload.Span.CopyTo(bytes.AsSpan(HeaderLength));
        return bytes;
    }

    public static bool TryDecode(ReadOnlyMemory<byte> data, out AppMessage? message)
    {
        message = null;
        if (data.Length < HeaderLength) return false;
        var span = data.Span;
        var length = BinaryPrimitives.ReadUInt16LittleEndian(span);
        if (length < HeaderLength || length > data.Length) return false;
        message = new AppMessage(
            BinaryPrimitives.ReadUInt16LittleEndian(span[2..]),
            BinaryPrimitives.ReadUInt16LittleEndian(span[4..]),
            data[HeaderLength..length].ToArray());
        return true;
    }

    public override string ToString() => $"app {Application} op {Opcode} \"{PayloadText}\"";
}
