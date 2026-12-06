using LIM.SharedKernel.Contracts;
using LIM.SharedKernel.Rebus;

namespace LIM.SharedKernel.Messages;

/// <summary>
/// Событие изменения состояния конкретного прибора на хосте.
/// </summary>
/// <remarks>
/// Используется для оперативного уведомления менеджмента об изменениях
/// без ожидания планового отчёта состояния.
/// </remarks>
public sealed class InstrumentStateChanged : RebusMessage
{
    public int SchemaVersion { get; set; } = 1;

    /// <summary>Идентификатор хоста.</summary>
    public required string HostId { get; set; }

    /// <summary>Идентификатор прибора.</summary>
    public Guid ConsumerInstrumentId { get; set; }

    /// <summary>Новое состояние коннектора.</summary>
    public Enums.ConnectorState NewState { get; set; }

    /// <summary>Предыдущее состояние (для аудита).</summary>
    public Enums.ConnectorState PreviousState { get; set; }

    /// <summary>Описание ошибки (если состояние Failed). Null для других состояний.</summary>
    public string? Error { get; set; }

    /// <summary>Момент изменения.</summary>
    public DateTimeOffset ChangedAt { get; set; }
}
