using LIM.SharedKernel.Contracts;
using LIM.SharedKernel.Rebus;

namespace LIM.SharedKernel.Messages;

public sealed record InstrumentMessageContext : IInstrumentMessageContext
{
    public Guid Id { get; init; }
    public Guid ConsumerInstrumentId { get; init; }
    public Guid SessionId { get; init; }
    public Guid? AcquisitionId { get; init; }
    public LIM.SharedKernel.Enums.InstrumentProfile? Profile { get; init; }
    public string Format { get; init; } = "";
    public string? ExternalMessageId { get; init; }
    public string RemoteAddress { get; init; } = "";
    public DateTimeOffset ReceivedAt { get; init; }
}

public sealed class ProtocolRecordData : RebusMessage, IProtocolRecord
{
    public int SchemaVersion { get; set; } = 1;
    public Guid Id { get; set; }
    public required InstrumentMessageContext Context { get; set; }
    IInstrumentMessageContext IProtocolRecord.Context => Context;
    public int Number { get; set; }
    public string Text { get; set; } = "";
    public bool IsComplete { get; set; }
}

public sealed class ReceivedInstrumentMessage : RebusMessage, IReceivedInstrumentMessage
{
    public int SchemaVersion { get; set; } = 1;
    public Guid Id { get; set; }
    public required InstrumentMessageContext Context { get; set; }
    IInstrumentMessageContext IReceivedInstrumentMessage.Context => Context;
    public string RawMessage { get; set; } = "";
    public string? LogicalMessage { get; set; }
}

public sealed class ReceivedOrder : RebusMessage, IReceivedOrder
{
    public int SchemaVersion { get; set; } = 1;
    public Guid Id { get; set; }
    public required InstrumentMessageContext Context { get; set; }
    IInstrumentMessageContext IReceivedOrder.Context => Context;
    public string? ExternalOrderId { get; set; }
    public required SpecimenData Specimen { get; set; }
    public required PatientContextData PatientContext { get; set; }
    public IReadOnlyList<string> InstrumentTestCodes { get; set; } = Array.Empty<string>();
    public string RawMessage { get; set; } = "";
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? AdditionalData { get; set; }
    ISpecimen IReceivedOrder.Specimen => Specimen;
    IPatientContext IReceivedOrder.PatientContext => PatientContext;
}

public sealed record InstrumentTestMappingData : IInstrumentTestMapping
{
    public Guid ConsumerInstrumentId { get; init; }
    public Guid TestId { get; init; }
    public string InstrumentTestCode { get; init; } = "";
    public string? InstrumentAssayNumber { get; init; }
}

public sealed record OrderQueryResult : IOrderQueryResult
{
    public bool IsReady { get; init; }
    public IReadOnlyList<OrderData> Orders { get; init; } = Array.Empty<OrderData>();
    public IReadOnlyList<InstrumentTestMappingData> TestMappings { get; init; } = Array.Empty<InstrumentTestMappingData>();
    IReadOnlyList<IOrder> IOrderQueryResult.Orders => Orders;
    IReadOnlyList<IInstrumentTestMapping> IOrderQueryResult.TestMappings => TestMappings;
}

public sealed class ExportResultData : RebusMessage, IExportResult
{
    public int SchemaVersion { get; set; } = 1;
    public Guid Id { get; set; }
    public Guid ConsumerInstrumentId { get; set; }
    public string Barcode { get; set; } = "";
    public string? ExternalOrderId { get; set; }
    public string? ExternalPatientId { get; set; }
    public string InstrumentTestCode { get; set; } = "";
    public required ResultValueData Value { get; set; }
    IResultValue IExportResult.Value => Value;
    public DateTimeOffset? MeasuredAt { get; set; }
}

public sealed class AssignmentSnapshotRequested : RebusMessage, IVersionedMessage
{
    public int SchemaVersion { get; set; } = 1;
    public string SourceId { get; set; } = "";
    public Guid Id { get; set; }
    public Guid ConsumerInstrumentId { get; set; }
    public string ReplyQueue { get; set; } = "";
}

public sealed class AssignmentSnapshot : RebusMessage, IVersionedMessage
{
    public int SchemaVersion { get; set; } = 1;
    public string SourceId { get; set; } = "";
    public Guid RequestId { get; set; }
    public Guid ConsumerInstrumentId { get; set; }
    public required IReadOnlyList<OrderChanged> Orders { get; set; }
    public required IReadOnlyList<InstrumentTestMappingData> TestMappings { get; set; }
}

public sealed class ExportDeliveryCompleted : RebusMessage, IVersionedMessage
{
    public int SchemaVersion { get; set; } = 1;
    public Guid Id { get; set; }
    public Guid ConsumerInstrumentId { get; set; }
    public required IReadOnlyList<Guid> ResultIds { get; set; }
    public DateTimeOffset CompletedAt { get; set; }
}
