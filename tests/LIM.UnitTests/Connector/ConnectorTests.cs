using LIM.Connector.Abstraction;
using LIM.Connector.Behavior.Host;
using LIM.Connector.Behavior.MessageHandler;
using LIM.Connector.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using ConnectorRuntime = LIM.Connector.Connector;

namespace LIM.UnitTests.Connector;

[Trait("Category", "Unit")]
public sealed class ConnectorTests
{
    [Theory]
    [InlineData(InstrumentProfile.DefaultAstm, typeof(AstmHost), typeof(AstmMessageHandler))]
    [InlineData(InstrumentProfile.Saphir400, typeof(AstmHost), typeof(Saphir400MessageHandler))]
    [InlineData(InstrumentProfile.Miura, typeof(MiuraHost), typeof(MiuraMessageHandler))]
    [InlineData(InstrumentProfile.AU480, typeof(BeckmanCoulterHost), typeof(AU480MessageHandler))]
    [InlineData(InstrumentProfile.Metascan, typeof(MetascanHost), typeof(MetascanMessageHandler))]
    [InlineData(InstrumentProfile.DefaultHl7, typeof(MllpHost), typeof(Hl7MessageHandler))]
    [InlineData(InstrumentProfile.MedicalSystem, typeof(MllpHost), typeof(MedicalSystemMessageHandler))]
    public async Task Constructor_InstrumentProfile_CreatesMatchingHostAndHandler(InstrumentProfile profile, Type hostType, Type handlerType)
    {
        var options = new ConnectorOptions { Instrument = new InstrumentOptions { Profile = profile } };

        await using var connector = new ConnectorRuntime(options, Mock.Of<IInstrumentDataService>(), NullLoggerFactory.Instance);

        Assert.IsType(hostType, connector.Host);
        Assert.IsType(handlerType, connector.Handler);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(65536)]
    public void Constructor_InvalidPort_RejectsConfiguration(int port)
    {
        var options = new ConnectorOptions { Transport = new TransportOptions { Port = port } };

        Assert.Throws<ArgumentOutOfRangeException>(() => new ConnectorRuntime(options, Mock.Of<IInstrumentDataService>(), NullLoggerFactory.Instance));
    }
}
