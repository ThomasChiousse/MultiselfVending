using System.Text;
using Vending.Hardware.Jofemar.JConnect;

namespace Vending.Hardware.Jofemar.Tests;

public class FrameTests
{
    [Fact]
    public void Crc_matches_the_standard_check_value_for_poly_8005() =>
        Assert.Equal(0xFEE8, Crc16.Compute(Encoding.ASCII.GetBytes("123456789"))); // CRC-16/BUYPASS

    [Fact]
    public void Table_crc_matches_jofemar_bitwise_reference()
    {
        var rng = new Random(42);
        for (var i = 0; i < 200; i++)
        {
            var data = new byte[rng.Next(0, 300)];
            rng.NextBytes(data);
            Assert.Equal(ReferenceCrc(data), Crc16.Compute(data));
        }
    }

    /// <summary>Straight port of FormatoTrama.CalculaCRC from Jofemar's simulator source.</summary>
    private static ushort ReferenceCrc(byte[] buffer)
    {
        ushort crc = 0;
        foreach (var b in buffer)
        {
            crc ^= (ushort)(b << 8);
            for (var j = 0; j < 8; j++)
                crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x8005) : (ushort)(crc << 1);
        }
        return crc;
    }

    [Fact]
    public void Machine_status_request_matches_the_jofemar_example()
    {
        // JConnect_LowLevelCOMsExample: app 402, op 100, data "0" → 7 bytes, id 0xCD.
        var app = new AppMessage(JConnectApplications.Vision, 100, "0"u8.ToArray()).Encode();
        Assert.Equal(new byte[] { 0x07, 0x00, 0x92, 0x01, 0x64, 0x00, 0x30 }, app);

        var frame = new JConnectFrame(FrameCode.Data, 0xCD, app).Encode();
        Assert.Equal(13, frame.Length); // flag, code, id, 7 data, 2 CRC, flag (as in the example)
        Assert.Equal([0xC0, 0x01, 0xCD], frame[..3]);
        Assert.Equal(0xC0, frame[^1]);

        var crc = Crc16.Compute([0xC0, 0x01, 0xCD, .. app]);
        Assert.Equal([(byte)(crc >> 8), (byte)crc], frame[10..12]); // high byte first
    }

    [Fact]
    public void Flag_and_escape_bytes_are_escaped_and_restored()
    {
        byte[] data = [0x01, 0xC0, 0x02, 0xDB, 0x03];
        var encoded = new JConnectFrame(FrameCode.Data, 0xC0, data).Encode(); // the id itself needs escaping
        Assert.DoesNotContain((byte)0xC0, encoded[1..^1]);

        var decoded = Assert.IsType<DecodeResult.Frame>(Assert.Single(new FrameDecoder().Feed(encoded))).Value;
        Assert.Equal(0xC0, decoded.Id);
        Assert.Equal(data, decoded.Data.ToArray());
    }

    [Fact]
    public void Decoder_handles_noise_split_chunks_and_back_to_back_frames()
    {
        var a = new JConnectFrame(FrameCode.Data, 1, "abc"u8.ToArray()).Encode();
        var b = JConnectFrame.Ack(7).Encode();
        byte[] stream = [0x55, 0x00, .. a, .. b];

        var decoder = new FrameDecoder();
        var results = new List<DecodeResult>();
        foreach (var chunk in stream.Chunk(3)) results.AddRange(decoder.Feed(chunk));

        Assert.Collection(results,
            r => Assert.Equal("abc"u8.ToArray(), Assert.IsType<DecodeResult.Frame>(r).Value.Data.ToArray()),
            r => Assert.Equal(FrameCode.Ack, Assert.IsType<DecodeResult.Frame>(r).Value.Code));
    }

    [Fact]
    public void Bad_crc_is_reported_with_the_frame_id_so_it_can_be_nacked()
    {
        var frame = new JConnectFrame(FrameCode.Data, 9, "x"u8.ToArray()).Encode();
        frame[3] ^= 0x01; // corrupt the data byte
        var corrupt = Assert.IsType<DecodeResult.Corrupt>(Assert.Single(new FrameDecoder().Feed(frame)));
        Assert.Equal((byte)9, corrupt.Id);
    }

    [Fact]
    public void App_message_round_trips_and_rejects_short_input()
    {
        var msg = AppMessage.Csv(402, 155, "AB12C", 0, 12, 1, 20, 1, 0, 0, 0);
        Assert.True(AppMessage.TryDecode(msg.Encode(), out var back));
        Assert.Equal("AB12C,0,12,1,20,1,0,0,0", back!.PayloadText);
        Assert.Equal(155, back.Opcode);
        Assert.False(AppMessage.TryDecode(new byte[] { 0x03, 0x00 }, out _));
    }

    [Fact]
    public void Oversized_frame_is_refused()
    {
        var big = new byte[600];
        Assert.Throws<InvalidOperationException>(() => new JConnectFrame(FrameCode.Data, 1, big).Encode());
    }
}
