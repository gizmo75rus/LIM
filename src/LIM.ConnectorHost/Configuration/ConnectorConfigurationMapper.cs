using LIM.SharedKernel.Contracts;
using LIM.SharedKernel.Enums;
using LIM.SharedKernel.Messages;

namespace LIM.ConnectorHost.Configuration;

/// <summary>
/// Преобразует контракт конфигурации из SharedKernel в ConnectorOptions для LIM.Connector.
/// </summary>
public static class ConnectorConfigurationMapper
{
    /// <summary>
    /// Преобразует IConnectorConfiguration в ConnectorOptions.
    /// </summary>
    public static LIM.Connector.Configuration.ConnectorOptions ToConnectorOptions(this IConnectorConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var transportMode = config.TransportMode switch
        {
            TransportMode.Server => LIM.Connector.Configuration.TransportMode.Server,
            TransportMode.Client => LIM.Connector.Configuration.TransportMode.Client,
            _ => throw new ArgumentOutOfRangeException(nameof(config.TransportMode), config.TransportMode, null)
        };

        var profile = config.Profile switch
        {
            InstrumentProfile.DefaultAstm => LIM.Connector.Configuration.InstrumentProfile.DefaultAstm,
            InstrumentProfile.Saphir400 => LIM.Connector.Configuration.InstrumentProfile.Saphir400,
            InstrumentProfile.Miura => LIM.Connector.Configuration.InstrumentProfile.Miura,
            InstrumentProfile.AU480 => LIM.Connector.Configuration.InstrumentProfile.AU480,
            InstrumentProfile.Metascan => LIM.Connector.Configuration.InstrumentProfile.Metascan,
            InstrumentProfile.DefaultHl7 => LIM.Connector.Configuration.InstrumentProfile.DefaultHl7,
            InstrumentProfile.MedicalSystem => LIM.Connector.Configuration.InstrumentProfile.MedicalSystem,
            InstrumentProfile.ThermoFisherScentific => LIM.Connector.Configuration.InstrumentProfile.ThermoFisherScentific,
            _ => throw new ArgumentOutOfRangeException(nameof(config.Profile), config.Profile, null)
        };

        return new LIM.Connector.Configuration.ConnectorOptions
        {
            Transport = new LIM.Connector.Configuration.TransportOptions
            {
                Mode = transportMode,
                Host = config.HostAddress,
                Port = config.Port
            },
            Instrument = new LIM.Connector.Configuration.InstrumentOptions
            {
                ConsumerInstrumentId = config.ConsumerInstrumentId,
                SystemName = config.SystemName,
                Name = config.AnalyzerName,
                Profile = profile,
                ExportInterval = config.ExportInterval
            }
        };
    }

    //TODO
    /// <summary>
    /// Преобразует ConnectorConfigurationData в ConnectorOptions.
    /// </summary>
    // public static LIM.Connector.Configuration.ConnectorOptions ToConnectorOptions(this ConnectorConfigurationData config)
    //     => config as IConnectorConfiguration ?? throw new ArgumentNullException(nameof(config))
    //         .ToConnectorOptions();
}
