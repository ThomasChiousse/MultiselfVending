namespace Vending.Hardware.Jofemar.JConnect;

/// <summary>
/// CRC16 used by J-Connect over RS232 (SP208M10N000EN rev.4): polynomial 0x8005, initial value 0,
/// MSB first, no reflection, no final XOR (a.k.a. CRC-16/BUYPASS). Computed over flag + code + id + data, before escaping.
/// </summary>
public static class Crc16
{
    private static readonly ushort[] Table = BuildTable();

    public static ushort Compute(ReadOnlySpan<byte> data)
    {
        ushort crc = 0;
        foreach (var b in data)
            crc = (ushort)((crc << 8) ^ Table[((crc >> 8) ^ b) & 0xFF]);
        return crc;
    }

    private static ushort[] BuildTable()
    {
        var table = new ushort[256];
        for (var i = 0; i < 256; i++)
        {
            var crc = (ushort)(i << 8);
            for (var bit = 0; bit < 8; bit++)
                crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x8005) : (ushort)(crc << 1);
            table[i] = crc;
        }
        return table;
    }
}
