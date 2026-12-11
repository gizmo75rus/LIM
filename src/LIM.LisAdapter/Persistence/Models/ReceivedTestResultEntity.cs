namespace LIM.LisAdapter.Persistence;

public sealed class ReceivedTestResultEntity
{
    public string TransportKey { get; set; } = "";
    public long Cursor { get; set; }
    public Guid Id { get; set; }
    public Guid ConsumerInstrumentId { get; set; }
    public string Payload { get; set; } = "";
    public DateTimeOffset StoredAt { get; set; }
    public DateTimeOffset? AcceptedByLisAt { get; set; }
    public Guid? OrderId { get; set; }
    public Guid? SpecimenId { get; set; }
    public int? ResearchId { get; set; }
    public int? OrderVersion { get; set; }
    public Guid? OrderedTestId { get; set; }
    public Guid? TestId { get; set; }
    public string? LisTestId { get; set; }
    public string? MatchReason { get; set; }
    public string ProcessingState { get; set; } = "Pending";
}
