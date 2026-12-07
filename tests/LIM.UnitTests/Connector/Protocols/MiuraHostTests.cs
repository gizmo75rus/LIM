using System.Text;
using LIM.Connector.Abstraction;
using LIM.Connector.Behavior.Host;
using LIM.Connector.Behavior.MessageHandler;
using LIM.Connector.Configuration;
using LIM.Connector.Models;
using LIM.Connector.Protocols.Astm;
using LIM.UnitTests.Connector.TestDoubles;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace LIM.UnitTests.Connector.Protocols;

[Trait("Category", "Unit")]
public sealed class MiuraHostTests
{
    private const byte STX = 0x02, ENQ = 0x05, ACK = 0x06, NAK = 0x15, KEEP_ALIVE = 0x16;
    private static AstmHost Create(TestTransportChannel channel, TestAstmClock? clock = null, MiuraOptions? options = null)
        => new(channel, NullLogger<AstmHost>.Instance, (options ?? new()).ConfigureAstm(new()), 1024 * 1024, clock ?? new TestAstmClock());

    [Fact]
    public async Task Receive_ResultsWireFixture_AcknowledgesEveryFrameAndSavesStructuredResultsWithoutEot()
    {
        var channel = new TestTransportChannel();
        await using var host = Create(channel);
        var data = new Mock<IInstrumentDataService>();
        var results = new List<IReceivedTestResult>();
        data.Setup(service => service.AcceptResultAsync(It.Is<IReceivedTestResult>(item => item.ConsumerInstrumentId == ConsumerInstrumentIds.Primary), It.IsAny<CancellationToken>())).Callback<IReceivedTestResult, CancellationToken>((result, _) => results.Add(result)).ReturnsAsync(AcceptanceStatus.Accepted);
        await using var handler = new MiuraMessageHandler(host, NullLogger<MiuraMessageHandler>.Instance, new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data.Object);
        var errors = new List<string>(); handler.Error += (_, error) => errors.Add(error);
        var exchange = MessageFixtures.ReadWireExchange("Miura/RevF/results.wire");
        foreach (var entry in exchange.Take(exchange.Count - 1))
        {
            if (entry.Sender == 'M')
            {
                var split = Math.Min(3, entry.Data.Length);
                channel.ReceiveBytes(entry.Data.AsMemory(0, split)); channel.ReceiveBytes(entry.Data.AsMemory(split));
                await host.FlushAsync().WaitAsync(TimeSpan.FromSeconds(5));
            }
            else
            {
                Assert.True(channel.SentBytes.TryDequeue(out var actual)); Assert.Equal(entry.Data, actual);
            }
        }
        await handler.DrainAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(errors);
        Assert.Equal(new[] { "f7", "f1" }, results.Select(result => result.InstrumentTestCode));
        Assert.All(results, result => Assert.Equal("6549909368", result.Barcode));
        Assert.Equal("2.247595", results[0].Value!.RawValue); Assert.Equal("1.1", results[1].Value!.RawValue);
        Assert.Equal("BOR", Assert.Single(results[0].Details!.Comments).Text); Assert.Empty(results[1].Details!.Comments);
        Assert.Equal("", results[0].ObservationTime); // Optional in revision F; never fabricate a timestamp.
        Assert.Contains("\u00023O|", results[0].RawMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("\r\u0003", results[0].RawMessage, StringComparison.Ordinal);
        Assert.Equal(AstmSessionState.Receiving, host.SessionState);
        channel.ReceiveBytes(exchange[^1].Data); await host.FlushAsync();
        Assert.Equal(AstmSessionState.Neutral, host.SessionState);
        Assert.Empty(channel.SentBytes);
        data.Verify(service => service.SaveMessageAsync(It.Is<IReceivedInstrumentMessage>(item => (item.Context.ConsumerInstrumentId == ConsumerInstrumentIds.Primary) && (item.Context.RemoteAddress == "127.0.0.1")), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Send_AnalysisRequestWireFixture_MatchesEveryByteIncludingCrLessPayloadAndChecksum()
    {
        var channel = new TestTransportChannel(); await using var host = Create(channel);
        var exchange = MessageFixtures.ReadWireExchange("Miura/RevF/analysis-request.wire");
        var records = exchange.Where(entry => entry.Data[0] == STX).Select(entry => Encoding.ASCII.GetString(entry.Data[2..^5]));
        var send = host.SendRecordsAsync(records);
        foreach (var entry in exchange)
        {
            await host.FlushAsync().WaitAsync(TimeSpan.FromSeconds(5));
            if (entry.Sender == 'H')
            {
                Assert.True(channel.SentBytes.TryDequeue(out var actual)); Assert.Equal(entry.Data, actual);
            }
            else channel.ReceiveBytes(entry.Data);
        }
        Assert.Equal(AstmTransmissionStatus.Completed, (await send.WaitAsync(TimeSpan.FromSeconds(5))).Status);
        Assert.Empty(channel.SentBytes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Receive_KeepAliveWhileWaitingForAck_DoesNotAcknowledgeRetryOrExtendDeadline(bool echo)
    {
        var channel = new TestTransportChannel(); var clock = new TestAstmClock();
        await using var host = Create(channel, clock, new() { EchoKeepAlive = echo });
        var send = host.SendRecordsAsync(new[] { "H|payload" }); await host.FlushAsync();
        channel.ReceiveBytes(new[] { ACK }); await host.FlushAsync();
        await clock.AdvanceAsync(TimeSpan.FromSeconds(10)); await host.FlushAsync();
        channel.ReceiveBytes(new[] { KEEP_ALIVE }); await host.FlushAsync();
        Assert.False(send.IsCompleted);
        Assert.Single(channel.SentBytes, bytes => bytes[0] == STX);
        Assert.Equal(echo ? 1 : 0, channel.SentBytes.Count(bytes => bytes[0] == KEEP_ALIVE));
        await clock.AdvanceAsync(TimeSpan.FromSeconds(5)); await host.FlushAsync();
        Assert.Equal(AstmTransmissionStatus.Failed, (await send.WaitAsync(TimeSpan.FromSeconds(5))).Status);
        Assert.Single(channel.SentBytes, bytes => bytes[0] == STX);
    }

    [Fact]
    public async Task Receive_KeepAliveWhileReceiving_DoesNotExtendThirtySecondDeadline()
    {
        var channel = new TestTransportChannel(); var clock = new TestAstmClock();
        await using var host = Create(channel, clock);
        channel.ReceiveBytes(new[] { ENQ }); await host.FlushAsync();
        await clock.AdvanceAsync(TimeSpan.FromSeconds(20)); await host.FlushAsync();
        channel.ReceiveBytes(new[] { KEEP_ALIVE }); await host.FlushAsync();
        await clock.AdvanceAsync(TimeSpan.FromSeconds(10)); await host.FlushAsync();
        Assert.Equal(AstmSessionState.Neutral, host.SessionState);
        Assert.Equal(new byte[] { ACK, KEEP_ALIVE }, channel.SentBytes.SelectMany(bytes => bytes));
    }

    [Fact]
    public async Task Send_MaximumRecord_Uses2048ByteFrameAndRejectsLargerBeforeEnquiry()
    {
        var channel = new TestTransportChannel(); await using var host = Create(channel); await host.FlushAsync();
        Assert.Throws<FormatException>(() => { _ = host.SendRecordsAsync(new[] { "H|" + new string('a', 2040) }); });
        Assert.Empty(channel.SentBytes);
        channel.OnWriteBytes = bytes => { if (bytes.Span[0] is ENQ or STX) channel.ReceiveBytes(new[] { ACK }); };
        var result = await host.SendRecordsAsync(new[] { "H|" + new string('a', 2039) + "\r" }).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(AstmTransmissionStatus.Completed, result.Status);
        Assert.Equal(2048, Assert.Single(channel.SentBytes, bytes => bytes[0] == STX).Length);
    }

    [Theory]
    [InlineData("cr")]
    [InlineData("etb")]
    [InlineData("oversize")]
    [InlineData("checksum")]
    [InlineData("keepalive-in-payload")]
    public async Task Receive_InvalidFrame_RejectsWithoutDeliveringRecord(string condition)
    {
        var channel = new TestTransportChannel(); await using var host = Create(channel);
        var received = new List<string>(); host.MessageReceived += (_, args) => received.Add(args.Data);
        var payload = condition switch
        {
            "cr" => "H|one\r",
            "oversize" => "H|" + new string('a', 2040),
            _ => "H|one"
        };
        var wire = AstmFrameCodec.Encode(1, Encoding.ASCII.GetBytes(payload), condition != "etb");
        if (condition == "checksum") wire[^4] = (byte)(wire[^4] == '0' ? '1' : '0');
        if (condition == "keepalive-in-payload")
        {
            wire[3] = KEEP_ALIVE;
            var checksum = AstmFrameCodec.Checksum(wire.AsSpan(1, wire.Length - 5));
            wire[^4] = (byte)checksum[0]; wire[^3] = (byte)checksum[1];
        }
        channel.ReceiveBytes(new[] { ENQ }); channel.ReceiveBytes(wire); await host.FlushAsync();
        Assert.Empty(received);
        Assert.Equal(new byte[] { ACK, NAK }, channel.SentBytes.SelectMany(bytes => bytes));
    }

    [Fact]
    public async Task Receive_StandardAstmProfile_StillRequiresCarriageReturn()
    {
        var channel = new TestTransportChannel(); await using var host = new AstmHost(channel, NullLogger<AstmHost>.Instance);
        channel.ReceiveBytes(new[] { ENQ });
        channel.ReceiveBytes(AstmFrameCodec.Encode(1, Encoding.ASCII.GetBytes("H|one"), true)); await host.FlushAsync();
        Assert.Equal(new byte[] { ACK, NAK }, channel.SentBytes.SelectMany(bytes => bytes));
    }
}
