using LIM.SharedKernel.Rebus;

namespace LIM.SharedKernel.Messages;

/// <summary>
/// Команда от менеджмента оборудования на удаление коннектора.
/// </summary>
/// <remarks>
/// Получатель должен остановить коннектор для указанного прибора
/// и освободить все связанные ресурсы. Если коннектор уже остановлен —
/// команда считается обработанной (no-op).
/// </remarks>
public sealed class RemoveInstrument : RebusMessage
{
    public int SchemaVersion { get; set; } = 1;

    /// <summary>Идентификатор хоста-получателя.</summary>
    public required string TargetHostId { get; set; }

    /// <summary>Идентификатор прибора для удаления.</summary>
    public required Guid ConsumerInstrumentId { get; set; }

    /// <summary>Ключ идемпотентности для защиты от дублирования команды.</summary>
    public required string IdempotencyKey { get; set; }

    /// <summary>Момент формирования команды.</summary>
    public DateTimeOffset SentAt { get; set; }
}
