using LIM.SharedKernel.Rebus;

namespace LIM.SharedKernel.Messages;

/// <summary>
/// Команда от менеджмента оборудования на перезапуск коннектора.
/// </summary>
/// <remarks>
/// Получатель должен остановить текущий коннектор и запустить его заново
/// с текущей конфигурацией. Используется когда коннектор упал, но
/// конфигурация не менялась. Если коннектор уже остановлен — команда
/// игнорируется (no-op).
/// </remarks>
public sealed class RestartInstrument : RebusMessage
{
    public int SchemaVersion { get; set; } = 1;

    /// <summary>Идентификатор хоста-получателя.</summary>
    public required string TargetHostId { get; set; }

    /// <summary>Идентификатор прибора для перезапуска.</summary>
    public required Guid ConsumerInstrumentId { get; set; }

    /// <summary>Ключ идемпотентности для защиты от дублирования команды.</summary>
    public required string IdempotencyKey { get; set; }

    /// <summary>Момент формирования команды.</summary>
    public DateTimeOffset SentAt { get; set; }
}
