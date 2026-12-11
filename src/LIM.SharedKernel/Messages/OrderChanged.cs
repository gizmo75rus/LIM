using LIM.SharedKernel.Rebus;
using System.Text.Json.Serialization;

namespace LIM.SharedKernel.Messages;

/// <summary>Полное состояние задания. Получатель учитывает Version при повторах и перестановке доставки.</summary>
public sealed class OrderChanged : RebusMessage
{
    public int SchemaVersion { get; set; } = 1;
    public Guid Id { get; set; }
    public required string SourceId { get; set; }
    public int Version { get; set; }
    public bool IsCancelled { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsCompleted { get; set; }
    public DateTimeOffset ChangedAt { get; set; }
    public required OrderData Order { get; set; }
}
