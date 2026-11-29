namespace LIM.Connector.Models;

public sealed record InstrumentResult(string? PatientId, string? Barcode, string TestCode, string Value,
    string Units, string ReferenceRange, string AbnormalFlag, string ValueType, string ObservationTime, string RawMessage);

public sealed record QualityControlResult(string Barcode, string Name, string LotNumber, string Mean,
    string StandardDeviation, string Value, string Units, string Flag, string Rule, string RawMessage);

public sealed record Analysis(string AssayNumber, string Code);

public sealed class Patient
{
    public string ExternalId { get; set; } = "";
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public DateTime? BirthDate { get; set; }
    public int? Gender { get; set; }
}

public sealed class Order
{
    public string? TaskId { get; set; }
    public int InstrumentId { get; set; }
    public string Number { get; set; } = "";
    public DateTime Date { get; set; }
    public string Barcode { get; set; } = "";
    public string Biomaterial { get; set; } = "";
    public string Type { get; set; } = "";
    public Patient Patient { get; set; } = new();
    public List<string> Analysis { get; set; } = new();
}

public sealed class MiuraOrder
{
    public int Id { get; set; }
    public string Barcode { get; set; } = "";
    public string AnalysisCode { get; set; } = "";
    public int? TubeColorId { get; set; }
    public int? PatientGender { get; set; }
    public string GetGender() => PatientGender == 1 ? "F" : "M";
    public string GetBioType() => TubeColorId == 3 ? "U" : "S";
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
