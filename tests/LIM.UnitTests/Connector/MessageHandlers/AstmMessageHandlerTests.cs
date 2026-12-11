using LIM.Connector.Abstraction;
using LIM.Connector.Behavior.MessageHandler;
using LIM.Connector.Configuration;
using LIM.Connector.Models;
using LIM.UnitTests.Connector.TestDoubles;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace LIM.UnitTests.Connector.MessageHandlers;

[Trait("Category", "Unit")]
public sealed class AstmMessageHandlerTests
{
    [Fact]
    public async Task Receive_SaphirQuery_UsesAssignmentCodeInsteadOfUpdatedMapping()
    {
        var host = new TestHost();
        var data = new Mock<IInstrumentDataService>(MockBehavior.Strict);
        var fixture = TestAssignments.Create(ConsumerInstrumentIds.Primary, "232000", tests: new[] { ("1", "NEW") });
        var order = fixture.Orders[0] with
        {
            TestConfigurationVersion = Guid.NewGuid(),
            Tests = new[] { fixture.Orders[0].Tests[0] with { InstrumentTestCode = "OLD", InstrumentAssayNumber = "42" } }
        };
        data.Setup(service => service.SaveMessageAsync(It.IsAny<IReceivedInstrumentMessage>(), It.IsAny<CancellationToken>())).ReturnsAsync(AcceptanceStatus.Accepted);
        data.Setup(service => service.SaveRecordAsync(It.IsAny<IProtocolRecord>(), It.IsAny<CancellationToken>())).ReturnsAsync(AcceptanceStatus.Accepted);
        data.Setup(service => service.GetOrdersAsync(ConsumerInstrumentIds.Primary, "232000", It.IsAny<CancellationToken>()))
            .ReturnsAsync(fixture with { Orders = new[] { order } });
        await using var handler = new Saphir400MessageHandler(host, NullLogger<Saphir400MessageHandler>.Instance,
            new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data.Object);

        host.Receive(MessageFixtures.Read("saphir-query.astm"));
        host.Complete();
        await handler.DrainAsync().WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Contains(host.Sent, value => value.StartsWith("O|1|232000|0|^^^42^OLD^0|"));
        Assert.DoesNotContain(host.Sent, value => value.Contains("NEW"));
        data.VerifyAll();
    }
    [Fact]
    public async Task Receive_SaphirQueryAcrossChunks_ReturnsRequestedTestsAfterEot()
    {
        // Arrange
        var host = new TestHost();
        var data = new Mock<IInstrumentDataService>(MockBehavior.Strict);
        data.Setup(service => service.SaveMessageAsync(It.IsAny<IReceivedInstrumentMessage>(), It.IsAny<CancellationToken>())).ReturnsAsync(AcceptanceStatus.Accepted);
        data.Setup(d => d.SaveRecordAsync(It.IsAny<IProtocolRecord>(), It.IsAny<CancellationToken>())).ReturnsAsync(AcceptanceStatus.Accepted);
        data.Setup(d => d.GetOrdersAsync(ConsumerInstrumentIds.Primary, "232000", It.IsAny<CancellationToken>())).ReturnsAsync(TestAssignments.Combine(new[] { TestAssignments.Create(ConsumerInstrumentIds.Primary, "232000", BiomaterialType.Serum, Sex.Unknown, ("1", "GLU")) }));
        await using var handler = new Saphir400MessageHandler(host, NullLogger<Saphir400MessageHandler>.Instance, new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data.Object);
        var query = MessageFixtures.Read("saphir-query.astm");

        // Act
        host.Receive(query[..7]); host.Receive(query[7..]);
        await handler.DrainAsync().WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Empty(host.Sent);
        host.Complete();
        await handler.DrainAsync().WaitAsync(TimeSpan.FromSeconds(3));

        // Assert
        Assert.Contains(host.Sent, s => s.StartsWith("O|1|232000|0|^^^1^GLU^0|"));
        Assert.Equal("L|1|N\r", host.Sent.Last());
        data.VerifyAll();
    }

    [Fact]
    public async Task Receive_BatchedResultRecords_PreservesOrderAndStoresFrameOnce()
    {
        var host = new TestHost();
        var data = new Mock<IInstrumentDataService>(MockBehavior.Strict);
        data.Setup(d => d.SaveRecordAsync(It.IsAny<IProtocolRecord>(), It.IsAny<CancellationToken>())).ReturnsAsync(AcceptanceStatus.Accepted);
        var packet = "H|\\^&|header\rP|1\rO|1|BAR\rR|1|GLU|5.6\rL|1|N\r";
        data.Setup(d => d.SaveMessageAsync(It.Is<IReceivedInstrumentMessage>(item => (item.Context.ConsumerInstrumentId == ConsumerInstrumentIds.Primary) && (item.Context.RemoteAddress == "127.0.0.1") && (item.RawMessage == packet)), It.IsAny<CancellationToken>())).ReturnsAsync(AcceptanceStatus.Accepted);
        await using var handler = new AstmMessageHandler(host, NullLogger<AstmMessageHandler>.Instance, new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data.Object);
        var errors = new List<string>();
        handler.Error += (_, e) => errors.Add(e);

        host.Receive(packet); host.Complete();
        await handler.DrainAsync().WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Empty(errors);
        data.Verify(d => d.SaveMessageAsync(It.Is<IReceivedInstrumentMessage>(item => (item.Context.ConsumerInstrumentId == ConsumerInstrumentIds.Primary) && (item.Context.RemoteAddress == "127.0.0.1") && (item.RawMessage == packet)), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Receive_MiuraAllQuery_ExpandsOrderAnalyses()
    {
        var host = new TestHost();
        var data = new Mock<IInstrumentDataService>(MockBehavior.Strict);
        data.Setup(service => service.SaveMessageAsync(It.IsAny<IReceivedInstrumentMessage>(), It.IsAny<CancellationToken>())).ReturnsAsync(AcceptanceStatus.Accepted);
        data.Setup(d => d.SaveRecordAsync(It.IsAny<IProtocolRecord>(), It.IsAny<CancellationToken>())).ReturnsAsync(AcceptanceStatus.Accepted);
        data.Setup(d => d.GetOrdersAsync(ConsumerInstrumentIds.Primary, null, It.IsAny<CancellationToken>())).ReturnsAsync(TestAssignments.Combine(new[]
        {
            TestAssignments.Create(ConsumerInstrumentIds.Primary, "BAR", BiomaterialType.Urine, Sex.Female, ("1", "f7"), ("2", "f1"))
        }));
        await using var handler = new MiuraMessageHandler(host, NullLogger<MiuraMessageHandler>.Instance, new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data.Object);

        host.Receive("H|\\^&|header\rQ|1|ALL||ALL||||||||O\rL|1|N\r"); host.Complete();
        await handler.DrainAsync().WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Single(host.Sent, s => s.StartsWith("P|"));
        Assert.Equal(2, host.Sent.Count(s => s.StartsWith("O|")));
        Assert.Contains(host.Sent, s => s.Contains("^^^f7") && s.Contains("|U|||F|"));
        data.VerifyAll();
    }

    [Fact]
    public async Task Receive_Au480Request_ReturnsFixedWidthReplyAndTerminator()
    {
        var host = new TestHost();
        var data = new Mock<IInstrumentDataService>(MockBehavior.Strict);
        data.Setup(d => d.GetOrdersAsync(ConsumerInstrumentIds.Primary, "705963", It.IsAny<CancellationToken>())).ReturnsAsync(TestAssignments.Combine(new[] { TestAssignments.Create(ConsumerInstrumentIds.Primary, "705963", BiomaterialType.Serum, Sex.Unknown, ("030", "GLU"), ("039", "ALT")) }));
        await using var handler = new AU480MessageHandler(host, NullLogger<AU480MessageHandler>.Instance, new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data.Object);
        var request = "R 000301 0001" + "705963".PadLeft(20);

        host.Receive(request);
        await handler.DrainAsync().WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Equal(new[] { "\x02" + "S" + request[1..] + "    E030039" + "\x03", "\x02SE\x03" }, host.Sent);
        data.VerifyAll();
    }

    [Fact]
    public async Task Receive_DisconnectedPartialMessage_DoesNotContaminateNextSession()
    {
        var host = new TestHost();
        var data = new Mock<IInstrumentDataService>(MockBehavior.Strict);
        data.Setup(d => d.SaveRecordAsync(It.IsAny<IProtocolRecord>(), It.IsAny<CancellationToken>())).ReturnsAsync(AcceptanceStatus.Accepted);
        const string complete = "H|\\^&|new\rP|1\rO|1|BAR\rR|1|GLU|5.6\rL|1|N\r";
        data.Setup(d => d.SaveMessageAsync(It.Is<IReceivedInstrumentMessage>(item => (item.Context.ConsumerInstrumentId == ConsumerInstrumentIds.Primary) && (item.Context.RemoteAddress == "127.0.0.1") && (item.RawMessage == complete)), It.IsAny<CancellationToken>())).ReturnsAsync(AcceptanceStatus.Accepted);
        await using var handler = new AstmMessageHandler(host, NullLogger<AstmMessageHandler>.Instance, new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data.Object);

        host.Receive("H|\\^&|old\rR|partial"); host.Disconnect();
        host.Receive(complete); host.Complete();
        await handler.DrainAsync().WaitAsync(TimeSpan.FromSeconds(3));

        data.VerifyAll();
    }

    [Fact]
    public async Task Receive_DisconnectDuringLisRequest_DoesNotSendReplyToAnotherSession()
    {
        var host = new TestHost();
        var data = new Mock<IInstrumentDataService>(MockBehavior.Strict);
        data.Setup(service => service.SaveMessageAsync(It.IsAny<IReceivedInstrumentMessage>(), It.IsAny<CancellationToken>())).ReturnsAsync(AcceptanceStatus.Accepted);
        data.Setup(d => d.SaveRecordAsync(It.IsAny<IProtocolRecord>(), It.IsAny<CancellationToken>())).ReturnsAsync(AcceptanceStatus.Accepted);
        data.Setup(d => d.GetOrdersAsync(ConsumerInstrumentIds.Primary, "232000", It.IsAny<CancellationToken>())).Callback(host.Disconnect).ReturnsAsync(TestAssignments.Combine(new[] { TestAssignments.Create(ConsumerInstrumentIds.Primary, "232000", BiomaterialType.Serum, Sex.Unknown, ("1", "GLU")) }));
        await using var handler = new Saphir400MessageHandler(host, NullLogger<Saphir400MessageHandler>.Instance, new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data.Object);
        var errors = new List<string>(); handler.Error += (_, e) => errors.Add(e);

        host.Receive(MessageFixtures.Read("saphir-query.astm")); host.Complete();
        await handler.DrainAsync().WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Empty(host.Sent);
        Assert.Single(errors);
        data.VerifyAll();
    }
}
