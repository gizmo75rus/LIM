using LIM.SharedKernel.Rebus;

namespace LIM.SharedKernel.Messages;

/// <summary>
/// Периодический heartbeat хоста коннекторов.
/// </summary>
public sealed class HostHeartbeat : RebusMessage
{
    public int SchemaVersion { get; set; } = 1;

    /// <summary>Идентификатор хоста.</summary>
    public required string HostId { get; set; }

    /// <summary>Момент отправки heartbeat.</summary>
    public DateTimeOffset SentAt { get; set; }

    /// <summary>Общее количество назначенных приборов.</summary>
    public int TotalInstruments { get; set; }

    /// <summary>Количество активных (Running) коннекторов.</summary>
    public int RunningInstruments { get; set; }
}
