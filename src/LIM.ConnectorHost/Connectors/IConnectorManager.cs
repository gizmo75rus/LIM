using LIM.SharedKernel.Contracts;

namespace LIM.ConnectorHost.Connectors;

public interface IConnectorManager
{
    Task ApplyConfigurationsAsync(IReadOnlyList<IConnectorConfiguration> configurations, CancellationToken cancellationToken = default);
    Task ApplyConfigurationAsync(IConnectorConfiguration configuration, CancellationToken cancellationToken = default);
    Task RemoveInstrumentAsync(Guid consumerInstrumentId, CancellationToken cancellationToken = default);
    Task RestartInstrumentAsync(Guid consumerInstrumentId, CancellationToken cancellationToken = default);
    IReadOnlyDictionary<Guid, ConnectorInstance> GetInstances();
    IHostStatus GetHostStatus();
}
