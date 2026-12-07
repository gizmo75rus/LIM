using LIM.Connector.Configuration;
using LIM.ConnectorHost.Configuration;
using LIM.SharedKernel.Contracts;
using LIM.SharedKernel.Enums;

namespace LIM.ConnectorHost.Connectors;

/// <summary>
/// Фабрика для создания ConnectorOptions из контракта конфигурации.
/// </summary>
public static class ConnectorFactory
{
    /// <summary>
    /// Создаёт ConnectorOptions из IConnectorConfiguration.
    /// </summary>
    public static ConnectorOptions Create(IConnectorConfiguration config)
    {
        return config.ToConnectorOptions();
    }
}
