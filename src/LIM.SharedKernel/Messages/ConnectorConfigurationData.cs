using LIM.SharedKernel.Contracts;
using LIM.SharedKernel.Enums;

namespace LIM.SharedKernel.Messages;

/// <summary>
/// Конкретная модель сериализации для конфигурации коннектора.
/// </summary>
public sealed record ConnectorConfigurationData : IConnectorConfiguration
{
    public Guid ConsumerInstrumentId { get; init; }
    public InstrumentProfile Profile { get; init; }
    public string SystemName { get; init; } = "";
    public string AnalyzerName { get; init; } = "";
    public TransportMode TransportMode { get; init; }
    public string HostAddress { get; init; } = "";
    public int Port { get; init; }
    public TimeSpan ExportInterval { get; init; } = TimeSpan.FromMinutes(1);
}
