namespace LIM.SharedKernel.Contracts;

/// <summary>
/// Фактическое состояние установленного прибора на хосте.
/// </summary>
public interface InstrumentStatus
{
    /// <summary>Идентификатор установленного прибора.</summary>
    Guid ConsumerInstrumentId { get; }

    /// <summary>Текущее состояние коннектора.</summary>
    Enums.ConnectorState State { get; }

    /// <summary>Последняя ошибка (null если нет).</summary>
    string? LastError { get; }

    /// <summary>Момент последнего heartbeat от коннектора.</summary>
    DateTimeOffset? LastHeartbeat { get; }
}
