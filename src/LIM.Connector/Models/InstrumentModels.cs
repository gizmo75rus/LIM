namespace LIM.Connector.Models;

/// <summary>An ordered logical record checkpoint. Storage implements durability and replay deduplication.</summary>
public sealed record MessageCheckpoint(string Format, string MessageId, int RecordNumber, string Record, bool IsComplete);

public sealed record InstrumentResult(string? PatientId, string? Barcode, string TestCode, string Value,
    string Units, string ReferenceRange, string AbnormalFlag, string ValueType, string ObservationTime, string RawMessage)
{
    public ResultDetails? Details { get; init; }
}

public sealed record QualityControlResult(string Barcode, string Name, string LotNumber, string Mean,
    string StandardDeviation, string Value, string Units, string Flag, string Rule, string RawMessage)
{
    public string TestCode { get; init; } = "";
    public string ObservationTime { get; init; } = "";
    public ResultDetails? Details { get; init; }
}

/// <summary>Original instrument metadata. Status and comment codes retain their protocol meaning.</summary>
public sealed record ResultDetails
{
    public string Status { get; init; } = "";
    public string DilutionFactor { get; init; } = "";
    public string ManualDilution { get; init; } = "";
    public string SampleType { get; init; } = "";
    public string PatientType { get; init; } = "";
    public string Rack { get; init; } = "";
    public string Position { get; init; } = "";
    public string OperatorId { get; init; } = "";
    public string AnalyzerId { get; init; } = "";
    public IReadOnlyList<InstrumentComment> Comments { get; init; } = Array.Empty<InstrumentComment>();
}

public sealed record InstrumentComment(string Source, string Text, string Type);

public sealed record Analysis(string AssayNumber, string Code)
{
    public string? Id { get; init; }
}

public enum PatientGender { Unknown, Female, Male }
public enum Biomaterial { Unknown, Serum, Urine, WholeBlood, Plasma, CerebrospinalFluid, OralFluid, HemolyzedBlood, Other }

public sealed class Patient
{
    public string ExternalId { get; set; } = "";
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public DateTime? BirthDate { get; set; }
    public PatientGender Gender { get; set; }
}

public sealed class Order
{
    public string? Id { get; set; }
    public Guid ConsumerInstrumentId { get; set; }
    public string Number { get; set; } = "";
    public DateTime Date { get; set; }
    public string Barcode { get; set; } = "";
    public Biomaterial Biomaterial { get; set; }
    public string Type { get; set; } = "";
    public Patient Patient { get; set; } = new();
    public List<Analysis> Analyses { get; set; } = new();
}

public sealed class TaskResult
{
    public int Id { get; set; }
    public string PatientExternalId { get; set; } = "";
    public string Barcode { get; set; } = "";
    public string OrderNumber { get; set; } = "";
    public string AnalysisCode { get; set; } = "";
    public string Result { get; set; } = "";
    public string Unit { get; set; } = "";
    public DateTime Date { get; set; }
    public string GetCode() => AnalysisCode;
    public string GetDate() => Date.ToString("yyyyMMddHHmmss");
}
