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

public abstract class ReceivedResultMessage : RebusMessage, IReceivedResult
{
    public int SchemaVersion { get; set; } = 1;
    public Guid Id { get; set; }
    public Guid? SourceMessageId { get; set; }
    public Guid ConsumerInstrumentId { get; set; }
    public InstrumentMessageContext? Context { get; set; }
    IInstrumentMessageContext? IReceivedResult.Context => Context;
    public string? RawMessage { get; set; }
    public string? PatientExternalId { get; set; }
    public string? ReferenceRange { get; set; }
    public string? ValueType { get; set; }
    public string? ObservationTime { get; set; }
    public InstrumentResultDetails? Details { get; set; }
    IInstrumentResultDetails? IReceivedResult.Details => Details;
    public string? InstrumentTestCode { get; set; }
    public ResultValueData? Value { get; set; }
    public string? InstrumentStatus { get; set; }
    public DateTimeOffset? MeasuredAt { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public List<ResultFlagData> Flags { get; set; } = new();
    public List<string> Comments { get; set; } = new();
    IResultValue? IReceivedResult.Value => Value;
    IReadOnlyList<IResultFlag> IReceivedResult.Flags => Flags;
    IReadOnlyList<string> IReceivedResult.Comments => Comments;

    protected void ReadWireValue(string value, string unit, string flag, string observationTime, string raw)
    {
        Value = new ResultValueData { RawValue = value, Unit = unit,
            NumericValue = decimal.TryParse(value, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var number) ? number : null };
        ObservationTime = observationTime;
        RawMessage = raw;
        if (!string.IsNullOrEmpty(flag)) Flags.Add(new ResultFlagData { Code = flag });
        MeasuredAt = ParseObservationTime(observationTime);
    }

    public static DateTimeOffset? ParseObservationTime(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        var normalized = System.Text.RegularExpressions.Regex.Replace(value, "([+-][0-9]{2})([0-9]{2})$", "$1:$2");
        return DateTimeOffset.TryParseExact(normalized, new[] { "yyyyMMddHHmmsszzz", "yyyyMMddHHmmss.FFFFFFFzzz" },
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var time) ? time : null;
    }

    /// <summary>Дополнительные сведения прибора без потери неизвестных полей JSON.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalData { get; set; }
}

public sealed class ReceivedTestResult : ReceivedResultMessage, IReceivedTestResult
{
    public ReceivedTestResult() { }
    public ReceivedTestResult(string? patientId, string? barcode, string code, string value, string unit,
        string referenceRange, string flag, string valueType, string observationTime, string raw)
    {
        PatientExternalId = patientId; Barcode = barcode; InstrumentTestCode = code;
        ReferenceRange = referenceRange; ValueType = valueType;
        ReadWireValue(value, unit, flag, observationTime, raw);
    }
    public string? Barcode { get; set; }
}

public sealed class ReceivedQualityControlResult : ReceivedResultMessage, IReceivedQualityControlResult
{
    public ReceivedQualityControlResult() { }
    public ReceivedQualityControlResult(string barcode, string name, string lot, string mean, string sd,
        string value, string unit, string flag, string rule, string raw)
    {
        Barcode = barcode; ControlMaterialCode = barcode; ControlMaterialName = name; LotNumber = lot;
        TargetMeanRaw = mean; TargetStandardDeviationRaw = sd; Rule = rule;
        TargetMean = decimal.TryParse(mean, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var m) ? m : null;
        TargetStandardDeviation = decimal.TryParse(sd, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var s) ? s : null;
        ReadWireValue(value, unit, flag, "", raw);
    }
    public string? Barcode { get; set; }
    public string? Rule { get; set; }
    public string? TargetMeanRaw { get; set; }
    public string? TargetStandardDeviationRaw { get; set; }
    public string? ControlMaterialCode { get; set; }
    public string? ControlMaterialName { get; set; }
    public string? LotNumber { get; set; }
    public string? ControlLevel { get; set; }
    public decimal? TargetMean { get; set; }
    public decimal? TargetStandardDeviation { get; set; }
}
