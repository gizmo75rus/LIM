namespace LIM.SharedKernel.Contracts;

/// <summary>Полученный результат до привязки к заданию и справочнику анализов.</summary>
public interface IReceivedTestResult
{
    Guid Id { get; }
    Guid? SourceMessageId { get; }
    Guid ConsumerInstrumentId { get; }
    string? Barcode { get; }
    string? InstrumentTestCode { get; }
    IResultValue? Value { get; }
    string? InstrumentStatus { get; }
    DateTimeOffset? MeasuredAt { get; }
    DateTimeOffset ReceivedAt { get; }
    IReadOnlyList<IResultFlag> Flags { get; }
    IReadOnlyList<string> Comments { get; }
}
