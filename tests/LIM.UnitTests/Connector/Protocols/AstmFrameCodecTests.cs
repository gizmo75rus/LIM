using System.Text;
using LIM.Connector.Protocols.Astm;

namespace LIM.UnitTests.Connector.Protocols;

[Trait("Category", "Unit")]
public sealed class AstmFrameCodecTests
{
    [Fact]
    public void Decode_OriginalWireBytes_ChecksChecksumWithoutTextConversion()
    {
        // 1 + H + | + 0xE9 + CR + ETX = 0x1EE, hence EE.
        byte[] wire = { 2, 49, 72, 124, 233, 13, 3, 69, 69, 13, 10 };

        var valid = AstmFrameCodec.TryDecode(wire, 63993, true, out var frame, out _);

        Assert.True(valid);
        Assert.Equal(new byte[] { 72, 124, 233, 13 }, frame!.Payload);
    }

    [Theory]
    [InlineData(63993, true)]
    [InlineData(63994, false)]
    public void Encode_PayloadLimit_Enforces64000ByteFrame(int length, bool valid)
    {
        var payload = Enumerable.Repeat((byte)'A', length).ToArray();

        if (!valid) { Assert.Throws<ArgumentOutOfRangeException>(() => AstmFrameCodec.Encode(1, payload, true)); return; }
        var wire = AstmFrameCodec.Encode(1, payload, true);

        Assert.Equal(64000, wire.Length);
        Assert.True(AstmFrameCodec.TryDecode(wire, 63993, true, out _, out _));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(10)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(18)]
    [InlineData(19)]
    [InlineData(20)]
    [InlineData(21)]
    [InlineData(22)]
    [InlineData(23)]
    public void Encode_RestrictedCharacter_RejectsPayload(int value)
    {
        Assert.Throws<FormatException>(() => AstmFrameCodec.Encode(1, new[] { (byte)value }, true));
    }

    [Fact]
    public void Decode_InvalidChecksum_RequiresExplicitCompatibilityException()
    {
        var wire = AstmFrameCodec.Encode(1, Encoding.ASCII.GetBytes("H|one\r"), true);
        wire[^4] = (byte)(wire[^4] == '0' ? '1' : '0');

        Assert.False(AstmFrameCodec.TryDecode(wire, 63993, true, out _, out _));
        Assert.True(AstmFrameCodec.TryDecode(wire, 63993, false, out _, out _));
        wire[^4] = (byte)'Z';
        Assert.False(AstmFrameCodec.TryDecode(wire, 63993, false, out _, out _));
    }
}
