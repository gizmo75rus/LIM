using LIM.SharedKernel.Contracts;
using LIM.SharedKernel.Enums;
using System.Text.Json.Serialization;
using LIM.SharedKernel.Serialization;

namespace LIM.SharedKernel.Messages;

// Конкретные модели сериализации; EF-сущности остаются внутри адаптера.
public sealed record OrderData : IOrder
{
    public Guid Id { get; init; }
    public string? ExternalOrderId { get; init; }
    public Guid ConsumerInstrumentId { get; init; }
    public required SpecimenData Specimen { get; init; }
    public required PatientContextData PatientContext { get; init; }
    public required IReadOnlyList<OrderedTestData> Tests { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? TestConfigurationVersion { get; init; }

    ISpecimen IOrder.Specimen => Specimen;
    IPatientContext IOrder.PatientContext => PatientContext;
    IReadOnlyList<IOrderedTest> IOrder.Tests => Tests;
}

public sealed record SpecimenData : ISpecimen
{
    public required string Barcode { get; init; }
    public BiomaterialType BiomaterialType { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonConverter(typeof(ExplicitOffsetDateTimeConverter))]
    public DateTimeOffset? CollectedAt { get; init; }
}

public sealed record OrderedTestData : IOrderedTest
{
    public Guid Id { get; init; }
    public string? ExternalId { get; init; }
    public Guid TestId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LisTestId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InstrumentTestCode { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InstrumentAssayNumber { get; init; }
}

public sealed record PatientContextData : IPatientContext
{
    public Sex Sex { get; init; }
    public PatientAgeData? Age { get; init; }
    public PregnancyStatus Pregnancy { get; init; }
    IPatientAge? IPatientContext.Age => Age;
}

public sealed record PatientAgeData : IPatientAge
{
    public int Value { get; init; }
    public AgeUnit Unit { get; init; }
    public DateTimeOffset AsOf { get; init; }
}
