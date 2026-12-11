namespace LIM.LisAdapter.Persistence;

/// <summary>Неизменяемая запись о результате сопоставления для курсорной выдачи ЛИС.</summary>
public sealed class ResultMatchChange
{
    public long Cursor { get; set; }
    public Guid ResultId { get; set; }
    public Guid ConsumerInstrumentId { get; set; }
    public DateTimeOffset ChangedAt { get; set; }
    public string ProcessingState { get; set; } = "";
    public string? MatchReason { get; set; }
    public Guid? OrderId { get; set; }
    public Guid? SpecimenId { get; set; }
    public int? OrderVersion { get; set; }
    public Guid? OrderedTestId { get; set; }
    public Guid? TestId { get; set; }
    public string? LisTestId { get; set; }
}
