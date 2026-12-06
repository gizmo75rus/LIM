using LIM.SharedKernel.Contracts;
using LIM.SharedKernel.Rebus;

namespace LIM.SharedKernel.Messages;

/// <summary>
/// Команда от менеджмента оборудования на применение конфигурации коннектора.
/// </summary>
/// <remarks>
/// Содержит полную конфигурацию для прибора. Получатель должен заменить
/// текущую конфигурацию на новую, перезапустив коннектор если он активен.
/// </remarks>
public sealed class ApplyConnectorConfiguration : RebusMessage
{
    public int SchemaVersion { get; set; } = 1;

    /// <summary>Идентификатор хоста-получателя.</summary>
    public required string TargetHostId { get; set; }

    /// <summary>Полная конфигурация коннектора.</summary>
    public required IConnectorConfiguration Configuration { get; set; }

    /// <summary>Ключ идемпотентности для защиты от дублирования команды.</summary>
    public required string IdempotencyKey { get; set; }

    /// <summary>Момент формирования команды.</summary>
    public DateTimeOffset SentAt { get; set; }
}
