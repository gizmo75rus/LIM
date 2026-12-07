namespace LIM.SharedKernel.Contracts;

public interface IReceivedResult : IVersionedMessage
{
    Guid Id { get; }
    Guid? SourceMessageId { get; }
    Guid ConsumerInstrumentId { get; }
    IInstrumentMessageContext? Context { get; }
    string? InstrumentTestCode { get; }
    IResultValue? Value { get; }
    string? InstrumentStatus { get; }
    DateTimeOffset? MeasuredAt { get; }
    DateTimeOffset ReceivedAt { get; }
    IReadOnlyList<IResultFlag> Flags { get; }
    IReadOnlyList<string> Comments { get; }
    string? RawMessage { get; }
    string? PatientExternalId { get; }
    string? ReferenceRange { get; }
    string? ValueType { get; }
    string? ObservationTime { get; }
    IInstrumentResultDetails? Details { get; }
}

public interface IInstrumentComment
{
    string Source { get; }
    string Text { get; }
    string Type { get; }
}

public interface IInstrumentResultDetails
{
    string Status { get; }
    string DilutionFactor { get; }
    string ManualDilution { get; }
    string SampleType { get; }
    string PatientType { get; }
    string Rack { get; }
    string Position { get; }
    string OperatorId { get; }
    string AnalyzerId { get; }
    IReadOnlyList<IInstrumentComment> Comments { get; }
}
