using LIM.Connector.Configuration;
using LIM.SharedKernel.Contracts;

namespace LIM.ConnectorHost.Configuration;

public static class ConnectorConfigurationMapper
{
    public static ConnectorOptions ToConnectorOptions(this IConnectorConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return new ConnectorOptions
        {
            Transport = new TransportOptions { Mode = config.TransportMode, Host = config.HostAddress, Port = config.Port },
            Instrument = new InstrumentOptions
            {
                ConsumerInstrumentId = config.ConsumerInstrumentId, SystemName = config.SystemName,
                Name = config.AnalyzerName, Profile = config.Profile, ExportInterval = config.ExportInterval
            }
        };
    }
}
