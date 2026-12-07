using System.Collections.Concurrent;
using LIM.Connector.Abstraction;
using LIM.Connector.Behavior.MessageHandler;
using LIM.Connector.Configuration;
using LIM.Connector.Models;
using LIM.UnitTests.Connector.TestDoubles;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace LIM.UnitTests.Connector.MessageHandlers;

[Trait("Category", "Unit")]
public sealed class ConsumerInstrumentIdentityTests
{
    [Fact]
    public async Task Receive_TwoInstancesOfSameProfileWithSameBarcode_UsesEachInstalledInstrumentKey()
    {
        var first = new TestHost(); var second = new TestHost();
        var data = new Mock<IInstrumentDataService>(MockBehavior.Strict);
        data.Setup(service => service.SaveMessageAsync(It.IsAny<IReceivedInstrumentMessage>(), It.IsAny<CancellationToken>())).ReturnsAsync(AcceptanceStatus.Accepted);
        var checkpoints = new ConcurrentBag<Guid>();
        data.Setup(service => service.SaveRecordAsync(It.IsAny<IProtocolRecord>(), It.IsAny<CancellationToken>()))
            .Callback<IProtocolRecord, CancellationToken>((record, _) => checkpoints.Add(record.Context.ConsumerInstrumentId)).ReturnsAsync(AcceptanceStatus.Accepted);
        data.Setup(service => service.GetOrdersAsync(ConsumerInstrumentIds.Primary, "SHARED", It.IsAny<CancellationToken>())).ReturnsAsync(TestAssignments.Combine(new[]
        {
            TestAssignments.Create(ConsumerInstrumentIds.Primary, "SHARED", BiomaterialType.Serum, Sex.Unknown, ("1", "GLU"))
        }));
        data.Setup(service => service.GetOrdersAsync(ConsumerInstrumentIds.Secondary, "SHARED", It.IsAny<CancellationToken>())).ReturnsAsync(TestAssignments.Combine(new[]
        {
            TestAssignments.Create(ConsumerInstrumentIds.Secondary, "SHARED", BiomaterialType.Serum, Sex.Unknown, ("2", "ALT"))
        }));
        await using var firstHandler = new Saphir400MessageHandler(first, NullLogger<Saphir400MessageHandler>.Instance,
            new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data.Object);
        await using var secondHandler = new Saphir400MessageHandler(second, NullLogger<Saphir400MessageHandler>.Instance,
            new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Secondary }, data.Object);

        const string query = "H|\\^&|||SAPHIR|||||||P\rQ|1|^SHARED\rL|1|N\r";
        first.Receive(query); first.Complete();
        second.Receive(query); second.Complete();
        await Task.WhenAll(firstHandler.DrainAsync(), secondHandler.DrainAsync()).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Contains(first.Sent, record => record.Contains("^^^1^GLU^0"));
        Assert.DoesNotContain(first.Sent, record => record.Contains("ALT"));
        Assert.Contains(second.Sent, record => record.Contains("^^^2^ALT^0"));
        Assert.DoesNotContain(second.Sent, record => record.Contains("GLU"));
        Assert.Equal(3, checkpoints.Count(id => id == ConsumerInstrumentIds.Primary));
        Assert.Equal(3, checkpoints.Count(id => id == ConsumerInstrumentIds.Secondary));
        data.Verify(service => service.GetOrdersAsync(ConsumerInstrumentIds.Primary, "SHARED", It.IsAny<CancellationToken>()), Times.Once);
        data.Verify(service => service.GetOrdersAsync(ConsumerInstrumentIds.Secondary, "SHARED", It.IsAny<CancellationToken>()), Times.Once);
        data.VerifyAll();
    }

    [Fact]
    public async Task Receive_ConfigurationIdentityChangesAfterConstruction_KeepsOriginalKeyForResultAndRawMessage()
    {
        var host = new TestHost(); var data = new Mock<IInstrumentDataService>(MockBehavior.Strict);
        var raw = MessageFixtures.Read("medical-result.hl7");
        data.Setup(service => service.AcceptResultAsync(It.Is<IReceivedTestResult>(item => item.ConsumerInstrumentId == ConsumerInstrumentIds.Primary), It.IsAny<CancellationToken>())).ReturnsAsync(AcceptanceStatus.Accepted);
        data.Setup(service => service.SaveMessageAsync(It.Is<IReceivedInstrumentMessage>(item => (item.Context.ConsumerInstrumentId == ConsumerInstrumentIds.Primary) && (item.Context.RemoteAddress == "127.0.0.1") && (item.RawMessage == raw)), It.IsAny<CancellationToken>())).ReturnsAsync(AcceptanceStatus.Accepted);
        var options = new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary };
        await using var handler = new MedicalSystemMessageHandler(host, NullLogger<MedicalSystemMessageHandler>.Instance, options, data.Object);
        options.ConsumerInstrumentId = ConsumerInstrumentIds.Secondary;

        host.Receive(raw); await handler.DrainAsync().WaitAsync(TimeSpan.FromSeconds(5));

        data.Verify(service => service.AcceptResultAsync(It.Is<IReceivedTestResult>(item => item.ConsumerInstrumentId == ConsumerInstrumentIds.Primary), It.IsAny<CancellationToken>()), Times.Once);
        data.Verify(service => service.SaveMessageAsync(It.Is<IReceivedInstrumentMessage>(item => (item.Context.ConsumerInstrumentId == ConsumerInstrumentIds.Primary) && (item.Context.RemoteAddress == "127.0.0.1") && (item.RawMessage == raw)), It.IsAny<CancellationToken>()), Times.Once);
        data.VerifyNoOtherCalls();
    }

    [Fact]
    public void Constructor_DirectHandlerWithoutInstalledInstrumentKey_RejectsConfiguration()
    {
        Assert.Throws<ArgumentException>(() => new AstmMessageHandler(new TestHost(), NullLogger<AstmMessageHandler>.Instance,
            new InstrumentOptions(), Mock.Of<IInstrumentDataService>()));
    }
}
