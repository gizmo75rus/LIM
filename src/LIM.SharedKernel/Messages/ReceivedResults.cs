using System.Text.Json;
using System.Text.Json.Serialization;
using LIM.SharedKernel.Contracts;
using LIM.SharedKernel.Rebus;

namespace LIM.SharedKernel.Messages;

public sealed class ResultValueData : IResultValue
{
    public string? RawValue { get; set; }
    public decimal? NumericValue { get; set; }
    public string? Unit { get; set; }
}

public sealed class ResultFlagData : IResultFlag
{
    public string? Code { get; set; }
    public string? Description { get; set; }
}

public abstract class ReceivedResultMessage : RebusMessage
{
    public int SchemaVersion { get; set; } = 1;
    public Guid Id { get; set; }
    public Guid? SourceMessageId { get; set; }
    public Guid ConsumerInstrumentId { get; set; }
    public string? InstrumentTestCode { get; set; }
    public ResultValueData? Value { get; set; }
    public string? InstrumentStatus { get; set; }
    public DateTimeOffset? MeasuredAt { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public List<ResultFlagData> Flags { get; set; } = new();
    public List<string> Comments { get; set; } = new();

    /// <summary>Дополнительные сведения прибора без потери неизвестных полей JSON.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalData { get; set; }
}

public sealed class ReceivedTestResult : ReceivedResultMessage, IReceivedTestResult
{
    public string? Barcode { get; set; }
    IResultValue? IReceivedTestResult.Value => Value;
    IReadOnlyList<IResultFlag> IReceivedTestResult.Flags => Flags;
    IReadOnlyList<string> IReceivedTestResult.Comments => Comments;
}

public sealed class ReceivedQualityControlResult : ReceivedResultMessage, IReceivedQualityControlResult
{
    public string? ControlMaterialCode { get; set; }
    public string? ControlMaterialName { get; set; }
    public string? LotNumber { get; set; }
    public string? ControlLevel { get; set; }
    public decimal? TargetMean { get; set; }
    public decimal? TargetStandardDeviation { get; set; }
    IResultValue? IReceivedQualityControlResult.Value => Value;
    IReadOnlyList<IResultFlag> IReceivedQualityControlResult.Flags => Flags;
    IReadOnlyList<string> IReceivedQualityControlResult.Comments => Comments;
}
