using System.Text;
using LIM.Connector.Protocols.Astm;
using LIM.UnitTests.Connector.TestDoubles;

namespace LIM.UnitTests.Connector.Protocols;

[Trait("Category", "Unit")]
public sealed class MiuraManualFixturesTests
{
    private const byte STX = 0x02, EOT = 0x04, ENQ = 0x05, ACK = 0x06, CR = 0x0D;
    private const string Root = "Miura/RevF/";

    [Theory]
    [InlineData("analysis-request.wire", 'H', 5)]
    [InlineData("results.wire", 'M', 8)]
    public void Decode_ReferenceExchange_AcceptsChecksumsSequenceAnd2048ByteLimit(string file, char sender, int count)
    {
        var exchange = MessageFixtures.ReadWireExchange(Root + file);
        var receiver = sender == 'H' ? 'M' : 'H';
        Assert.Equal(sender, exchange[0].Sender); Assert.Equal(new[] { ENQ }, exchange[0].Data);
        Assert.Equal(receiver, exchange[1].Sender); Assert.Equal(new[] { ACK }, exchange[1].Data);
        Assert.Equal(count * 2 + 3, exchange.Count);
        for (var index = 0; index < count; index++)
        {
            var transmission = exchange[2 + index * 2];
            Assert.Equal(sender, transmission.Sender);
            Assert.InRange(transmission.Data.Length, 7, 2048);
            Assert.True(AstmFrameCodec.TryDecode(transmission.Data, 2041, true, out var frame, out _));
            Assert.Equal((index + 1) % 8, frame!.Number);
            Assert.True(frame.IsFinal);
            Assert.DoesNotContain(CR, frame.Payload); // Rev F examples end the record at ETX, without an inner CR.
            if (index == 0) Assert.Equal("\\^&", Encoding.ASCII.GetString(frame.Payload).Split('|')[1]);
            var reply = exchange[3 + index * 2];
            Assert.Equal(receiver, reply.Sender); Assert.Equal(new[] { ACK }, reply.Data);
        }
        Assert.Equal(sender, exchange[^1].Sender); Assert.Equal(new[] { EOT }, exchange[^1].Data);
    }

    [Fact]
    public void Decode_PrintedAnalysisRequest_PreservesDocumentDelimiterAndChecksumErrors()
    {
        var frames = MessageFixtures.ReadWireExchange(Root + "analysis-request.printed.wire").Where(entry => entry.Data[0] == STX).ToArray();
        Assert.True(AstmFrameCodec.TryDecode(frames[0].Data, 2041, true, out var header, out _));
        Assert.Equal("\\\\^&", Encoding.ASCII.GetString(header!.Payload).Split('|')[1]);
        Assert.False(AstmFrameCodec.TryDecode(frames[^1].Data, 2041, true, out _, out _));
    }

    [Fact]
    public void Decode_PrintedResults_PreservesRepeatedFrameNumberForTraceability()
    {
        var frames = MessageFixtures.ReadWireExchange(Root + "results.printed.wire").Where(entry => entry.Data[0] == STX).ToArray();
        var numbers = new List<int>();
        foreach (var frame in frames)
        {
            Assert.True(AstmFrameCodec.TryDecode(frame.Data, 2041, true, out var decoded, out _));
            numbers.Add(decoded!.Number);
        }
        Assert.Equal(new[] { 1, 2, 3, 3, 4, 5, 6, 7 }, numbers);
    }

    [Fact]
    public void Decode_ResultsQuery_RepairsOnlyChecksumAndKeepsItsOriginalFrameNumber()
    {
        var printed = Assert.Single(MessageFixtures.ReadWireExchange(Root + "query-all-results.printed.wire"));
        var reference = Assert.Single(MessageFixtures.ReadWireExchange(Root + "query-all-results.wire"));
        Assert.False(AstmFrameCodec.TryDecode(printed.Data, 2041, true, out _, out _));
        Assert.True(AstmFrameCodec.TryDecode(reference.Data, 2041, true, out var frame, out _));
        Assert.Equal(2, frame!.Number); // Standalone example from §5.8, not a complete session.
        Assert.Equal(printed.Data[..^4], reference.Data[..^4]);
        var fields = Encoding.ASCII.GetString(frame.Payload).Split('|');
        Assert.Equal("Q", fields[0]); Assert.Equal("1", fields[1]);
        Assert.Equal("", fields[2]); Assert.Equal("", fields[4]); Assert.Equal("F", fields[12]);
        Assert.Equal("CD", Encoding.ASCII.GetString(reference.Data[^4..^2]));
    }
}
