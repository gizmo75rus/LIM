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
        var checkpoints = new ConcurrentBag<Guid>();
        data.Setup(service => service.SaveCheckpoint(It.IsAny<Guid>(), It.IsAny<MessageCheckpoint>()))
            .Callback<Guid, MessageCheckpoint>((id, _) => checkpoints.Add(id));
        data.Setup(service => service.GetOrders(ConsumerInstrumentIds.Primary, "SHARED")).Returns(new[]
        {
            new Order { ConsumerInstrumentId = ConsumerInstrumentIds.Primary, Barcode = "SHARED", Analyses = new() { new Analysis("1", "GLU") } }
        });
        data.Setup(service => service.GetOrders(ConsumerInstrumentIds.Secondary, "SHARED")).Returns(new[]
        {
            new Order { ConsumerInstrumentId = ConsumerInstrumentIds.Secondary, Barcode = "SHARED", Analyses = new() { new Analysis("2", "ALT") } }
        });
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
        data.Verify(service => service.GetOrders(ConsumerInstrumentIds.Primary, "SHARED"), Times.Once);
        data.Verify(service => service.GetOrders(ConsumerInstrumentIds.Secondary, "SHARED"), Times.Once);
        data.VerifyAll();
    }

    [Fact]
    public async Task Receive_ConfigurationIdentityChangesAfterConstruction_KeepsOriginalKeyForResultAndRawMessage()
    {
        var host = new TestHost(); var data = new Mock<IInstrumentDataService>(MockBehavior.Strict);
        var raw = MessageFixtures.Read("medical-result.hl7");
        data.Setup(service => service.SaveResult(ConsumerInstrumentIds.Primary, It.IsAny<InstrumentResult>()));
        data.Setup(service => service.SaveMessage(ConsumerInstrumentIds.Primary, "127.0.0.1", raw));
        var options = new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary };
        await using var handler = new MedicalSystemMessageHandler(host, NullLogger<MedicalSystemMessageHandler>.Instance, options, data.Object);
        options.ConsumerInstrumentId = ConsumerInstrumentIds.Secondary;

        host.Receive(raw); await handler.DrainAsync().WaitAsync(TimeSpan.FromSeconds(5));

        data.Verify(service => service.SaveResult(ConsumerInstrumentIds.Primary, It.IsAny<InstrumentResult>()), Times.Once);
        data.Verify(service => service.SaveMessage(ConsumerInstrumentIds.Primary, "127.0.0.1", raw), Times.Once);
        data.VerifyNoOtherCalls();
    }

    [Fact]
    public void Constructor_DirectHandlerWithoutInstalledInstrumentKey_RejectsConfiguration()
    {
        Assert.Throws<ArgumentException>(() => new AstmMessageHandler(new TestHost(), NullLogger<AstmMessageHandler>.Instance,
            new InstrumentOptions(), Mock.Of<IInstrumentDataService>()));
    }
}
