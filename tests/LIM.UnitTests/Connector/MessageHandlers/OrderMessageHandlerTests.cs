using LIM.Connector.Abstraction;
using LIM.Connector.Behavior.MessageHandler;
using LIM.Connector.Configuration;
using LIM.Connector.Models;
using LIM.UnitTests.Connector.TestDoubles;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace LIM.UnitTests.Connector.MessageHandlers;

[Trait("Category", "Unit")]
public sealed class OrderMessageHandlerTests
{
    [Theory]
    [InlineData(InstrumentProfile.Saphir400)]
    [InlineData(InstrumentProfile.AU480)]
    [InlineData(InstrumentProfile.MedicalSystem)]
    public async Task Receive_BarcodeQuery_CombinesAnalysesFromMatchingOrders(InstrumentProfile profile)
    {
        var host = new TestHost();
        var data = new Mock<IInstrumentDataService>(MockBehavior.Strict);
        if (profile != InstrumentProfile.AU480) data.Setup(service => service.SaveMessageAsync(It.IsAny<IReceivedInstrumentMessage>(), It.IsAny<CancellationToken>())).ReturnsAsync(AcceptanceStatus.Accepted);
        if (profile == InstrumentProfile.Saphir400) data.Setup(d => d.SaveRecordAsync(It.IsAny<IProtocolRecord>(), It.IsAny<CancellationToken>())).ReturnsAsync(AcceptanceStatus.Accepted);
        var instrument = new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Secondary, Profile = profile };
        data.Setup(d => d.GetOrdersAsync(ConsumerInstrumentIds.Secondary, "BAR-1", It.IsAny<CancellationToken>())).ReturnsAsync(TestAssignments.Combine(new[]
        {
            TestAssignments.Create(ConsumerInstrumentIds.Secondary, "BAR-1", BiomaterialType.Serum, Sex.Unknown, ("030", "GLU")),
            TestAssignments.Create(ConsumerInstrumentIds.Secondary, "BAR-1", BiomaterialType.Serum, Sex.Unknown, ("039", "ALT"))
        }));
        await using IMessageHandler handler = profile switch
        {
            InstrumentProfile.Saphir400 => new Saphir400MessageHandler(host, NullLogger<Saphir400MessageHandler>.Instance, instrument, data.Object),
            InstrumentProfile.AU480 => new AU480MessageHandler(host, NullLogger<AU480MessageHandler>.Instance, instrument, data.Object),
            _ => new MedicalSystemMessageHandler(host, NullLogger<MedicalSystemMessageHandler>.Instance, instrument, data.Object)
        };

        switch (profile)
        {
            case InstrumentProfile.Saphir400: host.Receive("H|\\^&|header\rQ|1|^BAR-1\rL|1|N\r"); host.Complete(); break;
            case InstrumentProfile.AU480: host.Receive("R 000301 0001" + "BAR-1".PadLeft(20)); break;
            default: host.Receive(MessageFixtures.Read("medical-query.hl7")); break;
        }
        await handler.DrainAsync().WaitAsync(TimeSpan.FromSeconds(3));

        var expected = profile switch
        {
            InstrumentProfile.Saphir400 => "^^^030^GLU^0\\^^^039^ALT^0",
            InstrumentProfile.AU480 => "E030039",
            _ => "DSP|3|2|GLU^ALT\r"
        };
        Assert.Contains(host.Sent, message => message.Contains(expected));
        data.VerifyAll();
    }

    [Theory]
    [InlineData(BiomaterialType.Serum, Sex.Female, "S", "F")]
    [InlineData(BiomaterialType.Urine, Sex.Male, "U", "M")]
    [InlineData(BiomaterialType.Unknown, Sex.Unknown, "S", "U")]
    public async Task Receive_MiuraQuery_MapsCommonOrderValuesToProtocol(BiomaterialType material, Sex gender, string expectedMaterial, string expectedGender)
    {
        var host = new TestHost();
        var data = new Mock<IInstrumentDataService>(MockBehavior.Strict);
        data.Setup(service => service.SaveMessageAsync(It.IsAny<IReceivedInstrumentMessage>(), It.IsAny<CancellationToken>())).ReturnsAsync(AcceptanceStatus.Accepted);
        data.Setup(d => d.SaveRecordAsync(It.IsAny<IProtocolRecord>(), It.IsAny<CancellationToken>())).ReturnsAsync(AcceptanceStatus.Accepted);
        data.Setup(d => d.GetOrdersAsync(ConsumerInstrumentIds.Secondary, null, It.IsAny<CancellationToken>())).ReturnsAsync(TestAssignments.Combine(new[]
        {
            TestAssignments.Create(ConsumerInstrumentIds.Secondary, "BAR", material, gender, ("1", "f7"))
        }));
        await using var handler = new MiuraMessageHandler(host, NullLogger<MiuraMessageHandler>.Instance, new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Secondary }, data.Object);

        host.Receive("H|\\^&|header\rQ|1|ALL||ALL||||||||O\rL|1|N\r"); host.Complete();
        await handler.DrainAsync().WaitAsync(TimeSpan.FromSeconds(3));

        var record = Assert.Single(host.Sent, message => message.StartsWith("O|"));
        var fields = record.Split('|');
        Assert.Equal(expectedMaterial, fields[15]);
        Assert.Equal(expectedGender, fields[18]);
        data.VerifyAll();
    }

    [Fact]
    public async Task Receive_MiuraOrdersWithSameBarcode_PreservesOrderBoundaries()
    {
        var host = new TestHost();
        var data = new Mock<IInstrumentDataService>(MockBehavior.Strict);
        data.Setup(service => service.SaveMessageAsync(It.IsAny<IReceivedInstrumentMessage>(), It.IsAny<CancellationToken>())).ReturnsAsync(AcceptanceStatus.Accepted);
        data.Setup(d => d.SaveRecordAsync(It.IsAny<IProtocolRecord>(), It.IsAny<CancellationToken>())).ReturnsAsync(AcceptanceStatus.Accepted);
        data.Setup(d => d.GetOrdersAsync(ConsumerInstrumentIds.Primary, null, It.IsAny<CancellationToken>())).ReturnsAsync(TestAssignments.Combine(new[]
        {
            TestAssignments.Create(ConsumerInstrumentIds.Primary, "BAR", BiomaterialType.Serum, Sex.Unknown, ("1", "f7")),
            TestAssignments.Create(ConsumerInstrumentIds.Primary, "BAR", BiomaterialType.Urine, Sex.Unknown, ("2", "f1"))
        }));
        await using var handler = new MiuraMessageHandler(host, NullLogger<MiuraMessageHandler>.Instance, new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data.Object);

        host.Receive("H|\\^&|header\rQ|1|ALL||ALL||||||||O\rL|1|N\r"); host.Complete();
        await handler.DrainAsync().WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Equal(new[] { "P|1|\r", "P|2|\r" }, host.Sent.Where(message => message.StartsWith("P|")));
        Assert.All(host.Sent.Where(message => message.StartsWith("O|")), record => Assert.StartsWith("O|1|BAR||", record));
        Assert.Contains(host.Sent, record => record.Contains("^^^f7") && record.Split('|')[15] == "S");
        Assert.Contains(host.Sent, record => record.Contains("^^^f1") && record.Split('|')[15] == "U");
        data.VerifyAll();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Receive_MiuraEmptyOrInvalidAssignment_DistinguishesNoWorkFromInvalidOrder(bool hasOrder)
    {
        var host = new TestHost();
        var data = new Mock<IInstrumentDataService>(MockBehavior.Strict);
        data.Setup(service => service.SaveMessageAsync(It.IsAny<IReceivedInstrumentMessage>(), It.IsAny<CancellationToken>())).ReturnsAsync(AcceptanceStatus.Accepted);
        data.Setup(d => d.SaveRecordAsync(It.IsAny<IProtocolRecord>(), It.IsAny<CancellationToken>())).ReturnsAsync(AcceptanceStatus.Accepted);
        data.Setup(d => d.GetOrdersAsync(ConsumerInstrumentIds.Primary, null, It.IsAny<CancellationToken>())).ReturnsAsync(TestAssignments.Combine(hasOrder ? new[] { TestAssignments.Create(ConsumerInstrumentIds.Primary, "BAR", BiomaterialType.Serum, Sex.Unknown) } : Array.Empty<OrderQueryResult>()));
        await using var handler = new MiuraMessageHandler(host, NullLogger<MiuraMessageHandler>.Instance, new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data.Object);

        var errors = new List<string>(); handler.Error += (_, error) => errors.Add(error);

        host.Receive("H|\\^&|header\rQ|1|ALL||ALL||||||||O\rL|1|N\r"); host.Complete();
        await handler.DrainAsync().WaitAsync(TimeSpan.FromSeconds(3));

        if (hasOrder)
        {
            Assert.Empty(host.Sent);
            Assert.NotEmpty(errors); // An order without tests violates the shared contract.
        }
        else
        {
            Assert.Empty(errors);
            Assert.Equal(2, host.Sent.Count);
            Assert.StartsWith("H|", host.Sent.First());
            Assert.Equal("L|1|I\r", host.Sent.Last());
        }
        data.VerifyAll();
    }

    [Fact]
    public async Task Receive_MiuraUnsupportedMaterial_ReportsErrorWithoutSendingWrongMaterial()
    {
        var host = new TestHost();
        var data = new Mock<IInstrumentDataService>(MockBehavior.Strict);
        data.Setup(service => service.SaveMessageAsync(It.IsAny<IReceivedInstrumentMessage>(), It.IsAny<CancellationToken>())).ReturnsAsync(AcceptanceStatus.Accepted);
        data.Setup(d => d.SaveRecordAsync(It.IsAny<IProtocolRecord>(), It.IsAny<CancellationToken>())).ReturnsAsync(AcceptanceStatus.Accepted);
        data.Setup(d => d.GetOrdersAsync(ConsumerInstrumentIds.Primary, null, It.IsAny<CancellationToken>())).ReturnsAsync(TestAssignments.Combine(new[]
        {
            TestAssignments.Create(ConsumerInstrumentIds.Primary, "BAR", BiomaterialType.WholeBlood, Sex.Unknown, ("1", "f7"))
        }));
        await using var handler = new MiuraMessageHandler(host, NullLogger<MiuraMessageHandler>.Instance, new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data.Object);
        var errors = new List<string>(); handler.Error += (_, error) => errors.Add(error);

        host.Receive("H|\\^&|header\rQ|1|ALL||ALL||||||||O\rL|1|N\r"); host.Complete();
        await handler.DrainAsync().WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Empty(host.Sent);
        Assert.Contains("WholeBlood", Assert.Single(errors));
        data.VerifyAll();
    }
}
