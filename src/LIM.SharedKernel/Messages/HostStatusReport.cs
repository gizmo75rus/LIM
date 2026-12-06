using LIM.SharedKernel.Contracts;
using LIM.SharedKernel.Rebus;

namespace LIM.SharedKernel.Messages;

/// <summary>
/// Отчёт фактического состояния хоста и всех назначенных приборов.
/// </summary>
public sealed class HostStatusReport : RebusMessage
{
    public int SchemaVersion { get; set; } = 1;

    /// <summary>Идентификатор хоста.</summary>
    public required string HostId { get; set; }

    /// <summary>Момент формирования отчёта.</summary>
    public DateTimeOffset SentAt { get; set; }

    /// <summary>Состояния всех назначенных приборов.</summary>
    public required IReadOnlyList<InstrumentStatus> Instruments { get; set; }
}
