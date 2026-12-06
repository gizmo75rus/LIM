using LIM.SharedKernel.Contracts;
using LIM.SharedKernel.Enums;

namespace LIM.SharedKernel.Messages;

/// <summary>
/// Конкретная модель сериализации для состояния хоста.
/// </summary>
public sealed record HostStatusData : IHostStatus
{
    public string HostId { get; init; } = "";
    public DateTimeOffset ConnectedAt { get; init; }
    public required IReadOnlyList<InstrumentStatusData> Instruments { get; init; }

    IReadOnlyList<InstrumentStatus> IHostStatus.Instruments => Instruments;
}

/// <summary>
/// Конкретная модель сериализации для состояния прибора.
/// </summary>
public sealed record InstrumentStatusData : InstrumentStatus
{
    public Guid ConsumerInstrumentId { get; init; }
    public ConnectorState State { get; init; }
    public string? LastError { get; init; }
    public DateTimeOffset? LastHeartbeat { get; init; }
}
