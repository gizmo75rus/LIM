namespace LIM.SharedKernel.Contracts;

public interface IInstrumentMessageContext
{
    Guid Id { get; }
    Guid ConsumerInstrumentId { get; }
    Guid SessionId { get; }
    Guid? AcquisitionId { get; }
    LIM.SharedKernel.Enums.InstrumentProfile? Profile { get; }
    string Format { get; }
    string? ExternalMessageId { get; }
    string RemoteAddress { get; }
    DateTimeOffset ReceivedAt { get; }
}

public interface IProtocolRecord : IVersionedMessage
{
    Guid Id { get; }
    IInstrumentMessageContext Context { get; }
    int Number { get; }
    string Text { get; }
    bool IsComplete { get; }
}

public interface IReceivedInstrumentMessage : IVersionedMessage
{
    Guid Id { get; }
    IInstrumentMessageContext Context { get; }
    string RawMessage { get; }
    string? LogicalMessage { get; }
}

public interface IReceivedOrder : IVersionedMessage
{
    Guid Id { get; }
    IInstrumentMessageContext Context { get; }
    string? ExternalOrderId { get; }
    ISpecimen Specimen { get; }
    IPatientContext PatientContext { get; }
    IReadOnlyList<string> InstrumentTestCodes { get; }
    string RawMessage { get; }
}

public interface IOrderQueryResult
{
    bool IsReady { get; }
    IReadOnlyList<IOrder> Orders { get; }
    IReadOnlyList<IInstrumentTestMapping> TestMappings { get; }
}

public interface IExportResult : IVersionedMessage
{
    Guid Id { get; }
    Guid ConsumerInstrumentId { get; }
    string Barcode { get; }
    string? ExternalOrderId { get; }
    string? ExternalPatientId { get; }
    string InstrumentTestCode { get; }
    IResultValue Value { get; }
    DateTimeOffset? MeasuredAt { get; }
}

public enum AcceptanceStatus { Accepted, AlreadyAccepted }
