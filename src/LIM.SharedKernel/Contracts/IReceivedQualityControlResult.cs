namespace LIM.SharedKernel.Contracts;

/// <summary>Контроль качества хранится отдельно от пациентских результатов.</summary>
public interface IReceivedQualityControlResult
{
    Guid Id { get; }
    Guid? SourceMessageId { get; }
    Guid ConsumerInstrumentId { get; }
    string? InstrumentTestCode { get; }
    string? ControlMaterialCode { get; }
    string? ControlMaterialName { get; }
    string? LotNumber { get; }
    string? ControlLevel { get; }
    IResultValue? Value { get; }
    decimal? TargetMean { get; }
    decimal? TargetStandardDeviation { get; }
    DateTimeOffset? MeasuredAt { get; }
    DateTimeOffset ReceivedAt { get; }
    string? InstrumentStatus { get; }
    IReadOnlyList<IResultFlag> Flags { get; }
    IReadOnlyList<string> Comments { get; }
}
