using LIM.Connector.Abstraction;
using LIM.Connector.Behavior.MessageHandler;
using LIM.Connector.Behavior.Host;
using LIM.Connector.Configuration;
using LIM.Connector.Models;
using LIM.Connector.Protocols.Astm;
using LIM.UnitTests.Connector.TestDoubles;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using System.Text;

namespace LIM.UnitTests.Connector.MessageHandlers;

[Trait("Category", "Unit")]
public sealed class AstmRecoveryTests
{
    private const string CompleteResult = "H|\\^&|MESSAGE-1\rP|1\rO|1|BAR\rR|1|GLU|5.6\rL|1|N\r";

    [Fact]
    public async Task Receive_DisconnectBeforeAcceptedRecordNotification_PreservesLogicalMessageOrder()
    {
        var channel = new TestTransportChannel { Encoding = Encoding.Latin1 };
        await using var host = new AstmHost(channel, NullLogger<AstmHost>.Instance);
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        host.MessageReceived += (_, args) =>
        {
            if (!args.Data.StartsWith("L|")) return;
            entered.TrySetResult(true);
            release.Task.GetAwaiter().GetResult();
        };
        var data = new Mock<IInstrumentDataService>();
        await using var handler = new AstmMessageHandler(host, NullLogger<AstmMessageHandler>.Instance, new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data.Object);
        var records = CompleteResult.Split('\r', StringSplitOptions.RemoveEmptyEntries);
        channel.ReceiveBytes(new byte[] { 5 }.Concat(records.Take(4).SelectMany((record, index) => AstmFrameCodec.Encode(index + 1, Encoding.Latin1.GetBytes(record + "\r"), true))).ToArray());
        await host.FlushAsync(); await handler.DrainAsync();

        channel.ReceiveBytes(AstmFrameCodec.Encode(5, Encoding.Latin1.GetBytes(records[4] + "\r"), true));
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            channel.Disconnect();
        }
        finally { release.TrySetResult(true); }
        await host.FlushAsync(); await handler.DrainAsync();

        data.Verify(service => service.SaveRecordAsync(It.Is<IProtocolRecord>(item => item.Context.ConsumerInstrumentId == ConsumerInstrumentIds.Primary && (item.IsComplete)), It.IsAny<CancellationToken>()), Times.Once);
        data.Verify(service => service.SaveMessageAsync(It.Is<IReceivedInstrumentMessage>(item => (item.Context.ConsumerInstrumentId == ConsumerInstrumentIds.Primary) && (item.Context.RemoteAddress == "127.0.0.1")), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Receive_CompletedMessageThenIncompleteTail_PreservesDataBeforeEotAndAfterTimeout()
    {
        var host = new TestHost();
        var data = new Mock<IInstrumentDataService>();
        var checkpoints = new List<IProtocolRecord>();
        data.Setup(service => service.SaveRecordAsync(It.Is<IProtocolRecord>(item => item.Context.ConsumerInstrumentId == ConsumerInstrumentIds.Primary), It.IsAny<CancellationToken>())).Callback<IProtocolRecord, CancellationToken>((checkpoint, _) => checkpoints.Add(checkpoint)).ReturnsAsync(AcceptanceStatus.Accepted);
        await using var handler = new AstmMessageHandler(host, NullLogger<AstmMessageHandler>.Instance, new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data.Object);

        host.Receive(CompleteResult);
        await handler.DrainAsync();
        data.Verify(service => service.SaveMessageAsync(It.Is<IReceivedInstrumentMessage>(item => (item.Context.ConsumerInstrumentId == ConsumerInstrumentIds.Primary) && (item.Context.RemoteAddress == "127.0.0.1") && (item.RawMessage == CompleteResult)), It.IsAny<CancellationToken>()), Times.Once);
        host.Receive("H|\\^&|MESSAGE-2\rP|partial");
        host.RaiseError("ASTM receive timeout."); host.Complete(AstmSessionEndReason.TimedOut);
        await handler.DrainAsync();

        data.Verify(service => service.SaveMessageAsync(It.Is<IReceivedInstrumentMessage>(item => (item.Context.ConsumerInstrumentId == ConsumerInstrumentIds.Primary) && (item.Context.RemoteAddress == "127.0.0.1") && (item.RawMessage == CompleteResult)), It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(5, checkpoints.Count(checkpoint => checkpoint.Context.ExternalMessageId == "MESSAGE-1"));
        Assert.True(checkpoints[4].IsComplete);
        Assert.Equal(Enumerable.Range(1, 5), checkpoints.Take(5).Select(checkpoint => checkpoint.Number));
        Assert.Equal("MESSAGE-2", checkpoints[^1].Context.ExternalMessageId);
        Assert.False(checkpoints[^1].IsComplete);
    }

    [Fact]
    public async Task Receive_LineFailureBeforeTerminator_SavesCheckpointsForAcceptedRecords()
    {
        var host = new TestHost();
        var data = new Mock<IInstrumentDataService>();
        var checkpoints = new List<IProtocolRecord>();
        data.Setup(service => service.SaveRecordAsync(It.Is<IProtocolRecord>(item => item.Context.ConsumerInstrumentId == ConsumerInstrumentIds.Primary), It.IsAny<CancellationToken>())).Callback<IProtocolRecord, CancellationToken>((checkpoint, _) => checkpoints.Add(checkpoint)).ReturnsAsync(AcceptanceStatus.Accepted);
        await using var handler = new AstmMessageHandler(host, NullLogger<AstmMessageHandler>.Instance, new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data.Object);

        host.Receive(CompleteResult[..CompleteResult.IndexOf("L|", StringComparison.Ordinal)]);
        host.Disconnect();
        await handler.DrainAsync();

        Assert.Equal(4, checkpoints.Count);
        Assert.All(checkpoints, checkpoint => Assert.False(checkpoint.IsComplete));
        Assert.Equal("R|1|GLU|5.6\r", checkpoints[^1].Text);
        data.Verify(service => service.SaveMessageAsync(It.Is<IReceivedInstrumentMessage>(item => (true)), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Receive_DynamicDelimitersAndLowercaseTypes_UsesHeaderAndRecognizesHierarchy()
    {
        var host = new TestHost();
        var data = new Mock<IInstrumentDataService>();
        const string message = "h!~$&!MESSAGE-1\rp!1\ro!1!BAR\rr!1!GLU!5.6\rl!1!N\r";
        await using var handler = new AstmMessageHandler(host, NullLogger<AstmMessageHandler>.Instance, new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data.Object);

        host.Receive(message);
        await handler.DrainAsync();

        data.Verify(service => service.SaveMessageAsync(It.Is<IReceivedInstrumentMessage>(item => (item.Context.ConsumerInstrumentId == ConsumerInstrumentIds.Primary) && (item.Context.RemoteAddress == "127.0.0.1") && (item.RawMessage == message)), It.IsAny<CancellationToken>()), Times.Once);
        data.Verify(service => service.SaveRecordAsync(It.Is<IProtocolRecord>(item => item.Context.ConsumerInstrumentId == ConsumerInstrumentIds.Primary && (item.Context.ExternalMessageId == "MESSAGE-1" && item.IsComplete)), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Receive_ResultWithoutOrder_RejectsHierarchyAndRetainsHeaderCheckpoint()
    {
        var host = new TestHost();
        var data = new Mock<IInstrumentDataService>();
        await using var handler = new AstmMessageHandler(host, NullLogger<AstmMessageHandler>.Instance, new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data.Object);
        var errors = new List<string>(); handler.Error += (_, error) => errors.Add(error);

        host.Receive("H|\\^&|MESSAGE-1\rR|1|GLU|5.6\r");
        await handler.DrainAsync();

        Assert.Contains("requires an order", Assert.Single(errors));
        data.Verify(service => service.SaveRecordAsync(It.Is<IProtocolRecord>(item => item.Context.ConsumerInstrumentId == ConsumerInstrumentIds.Primary && (item.Number == 1)), It.IsAny<CancellationToken>()), Times.Once);
        data.Verify(service => service.SaveRecordAsync(It.Is<IProtocolRecord>(item => item.Context.ConsumerInstrumentId == ConsumerInstrumentIds.Primary && (item.Number != 1)), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Receive_CheckpointFailure_DoesNotApplyIncompleteMessageAndReportsError()
    {
        var host = new TestHost();
        var data = new Mock<IInstrumentDataService>();
        data.Setup(service => service.SaveRecordAsync(It.Is<IProtocolRecord>(item => item.Context.ConsumerInstrumentId == ConsumerInstrumentIds.Primary && (item.Number == 4)), It.IsAny<CancellationToken>())).Throws(new IOException("Checkpoint store unavailable"));
        await using var handler = new AstmMessageHandler(host, NullLogger<AstmMessageHandler>.Instance, new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data.Object);
        var errors = new List<string>(); handler.Error += (_, error) => errors.Add(error);

        host.Receive(CompleteResult);
        await handler.DrainAsync();

        Assert.Contains(errors, error => error.Contains("Checkpoint store unavailable"));
        data.Verify(service => service.SaveMessageAsync(It.Is<IReceivedInstrumentMessage>(item => (true)), It.IsAny<CancellationToken>()), Times.Never);
        data.Verify(service => service.SaveRecordAsync(It.Is<IProtocolRecord>(item => item.Context.ConsumerInstrumentId == ConsumerInstrumentIds.Primary && (item.IsComplete)), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Receive_QueryWhileLineBusy_RetainsResponseUntilLineBecomesAvailable()
    {
        var host = new TestHost { TransmissionOutcome = AstmTransmissionStatus.Busy };
        var data = new Mock<IInstrumentDataService>();
        data.Setup(service => service.GetOrdersAsync(ConsumerInstrumentIds.Primary, "232000", It.IsAny<CancellationToken>())).ReturnsAsync(TestAssignments.Combine(new[] { TestAssignments.Create(ConsumerInstrumentIds.Primary, "232000", BiomaterialType.Serum, Sex.Unknown, ("1", "GLU")) }));
        await using var handler = new Saphir400MessageHandler(host, NullLogger<Saphir400MessageHandler>.Instance, new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data.Object);

        host.Receive(MessageFixtures.Read("saphir-query.astm")); host.Complete();
        await handler.DrainAsync();
        Assert.Empty(host.Sent);
        host.TransmissionOutcome = AstmTransmissionStatus.Completed; host.MakeLineAvailable();
        await handler.DrainAsync();

        Assert.Contains(host.Sent, record => record.Contains("^^^1^GLU^0"));
        Assert.Equal("L|1|N\r", host.Sent.Last());
    }
}
