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
        if (profile == InstrumentProfile.Saphir400) data.Setup(d => d.SaveCheckpoint(It.IsAny<Guid>(), It.IsAny<MessageCheckpoint>()));
        var instrument = new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Secondary, Profile = profile };
        data.Setup(d => d.GetOrders(ConsumerInstrumentIds.Secondary, "BAR-1")).Returns(new[]
        {
            new Order { Id = "ORDER-1", ConsumerInstrumentId = ConsumerInstrumentIds.Secondary, Barcode = "BAR-1", Analyses = new() { new Analysis("030", "GLU") { Id = "A1" } } },
            new Order { Id = "ORDER-2", ConsumerInstrumentId = ConsumerInstrumentIds.Secondary, Barcode = "BAR-1", Analyses = new() { new Analysis("039", "ALT") { Id = "A2" } } }
        });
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
    [InlineData(Biomaterial.Serum, PatientGender.Female, "S", "F")]
    [InlineData(Biomaterial.Urine, PatientGender.Male, "U", "M")]
    [InlineData(Biomaterial.Unknown, PatientGender.Unknown, "S", "U")]
    public async Task Receive_MiuraQuery_MapsCommonOrderValuesToProtocol(Biomaterial material, PatientGender gender, string expectedMaterial, string expectedGender)
    {
        var host = new TestHost();
        var data = new Mock<IInstrumentDataService>(MockBehavior.Strict);
        data.Setup(d => d.SaveCheckpoint(It.IsAny<Guid>(), It.IsAny<MessageCheckpoint>()));
        data.Setup(d => d.GetOrders(ConsumerInstrumentIds.Secondary, null)).Returns(new[]
        {
            new Order { ConsumerInstrumentId = ConsumerInstrumentIds.Secondary, Barcode = "BAR", Biomaterial = material, Patient = new Patient { Gender = gender }, Analyses = new() { new Analysis("1", "f7") } }
        });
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
        data.Setup(d => d.SaveCheckpoint(It.IsAny<Guid>(), It.IsAny<MessageCheckpoint>()));
        data.Setup(d => d.GetOrders(ConsumerInstrumentIds.Primary, null)).Returns(new[]
        {
            new Order { Id = "ORDER-1", ConsumerInstrumentId = ConsumerInstrumentIds.Primary, Barcode = "BAR", Biomaterial = Biomaterial.Serum, Analyses = new() { new Analysis("1", "f7") } },
            new Order { Id = "ORDER-2", ConsumerInstrumentId = ConsumerInstrumentIds.Primary, Barcode = "BAR", Biomaterial = Biomaterial.Urine, Analyses = new() { new Analysis("2", "f1") } }
        });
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
    public async Task Receive_MiuraWithoutAnalyses_ReturnsEmptyWorkList(bool hasOrder)
    {
        var host = new TestHost();
        var data = new Mock<IInstrumentDataService>(MockBehavior.Strict);
        data.Setup(d => d.SaveCheckpoint(It.IsAny<Guid>(), It.IsAny<MessageCheckpoint>()));
        data.Setup(d => d.GetOrders(ConsumerInstrumentIds.Primary, null)).Returns(hasOrder ? new[] { new Order { ConsumerInstrumentId = ConsumerInstrumentIds.Primary, Barcode = "BAR" } } : Array.Empty<Order>());
        await using var handler = new MiuraMessageHandler(host, NullLogger<MiuraMessageHandler>.Instance, new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data.Object);

        host.Receive("H|\\^&|header\rQ|1|ALL||ALL||||||||O\rL|1|N\r"); host.Complete();
        await handler.DrainAsync().WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Equal(2, host.Sent.Count);
        Assert.StartsWith("H|", host.Sent.First());
        Assert.Equal("L|1|I\r", host.Sent.Last());
        data.VerifyAll();
    }

    [Fact]
    public async Task Receive_MiuraUnsupportedMaterial_ReportsErrorWithoutSendingWrongMaterial()
    {
        var host = new TestHost();
        var data = new Mock<IInstrumentDataService>(MockBehavior.Strict);
        data.Setup(d => d.SaveCheckpoint(It.IsAny<Guid>(), It.IsAny<MessageCheckpoint>()));
        data.Setup(d => d.GetOrders(ConsumerInstrumentIds.Primary, null)).Returns(new[]
        {
            new Order { ConsumerInstrumentId = ConsumerInstrumentIds.Primary, Barcode = "BAR", Biomaterial = Biomaterial.WholeBlood, Analyses = new() { new Analysis("1", "f7") } }
        });
        await using var handler = new MiuraMessageHandler(host, NullLogger<MiuraMessageHandler>.Instance, new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data.Object);
        var errors = new List<string>(); handler.Error += (_, error) => errors.Add(error);

        host.Receive("H|\\^&|header\rQ|1|ALL||ALL||||||||O\rL|1|N\r"); host.Complete();
        await handler.DrainAsync().WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Empty(host.Sent);
        Assert.Contains("WholeBlood", Assert.Single(errors));
        data.VerifyAll();
    }
}
