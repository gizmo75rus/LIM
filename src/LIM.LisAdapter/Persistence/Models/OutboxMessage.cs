namespace LIM.LisAdapter.Persistence;

public sealed class OutboxMessage
{
    public string Kind { get; set; } = nameof(LIM.SharedKernel.Messages.OrderChanged);
    public string? DestinationQueue { get; set; }
    public long Sequence { get; set; }
    public Guid Id { get; set; }
    public string Payload { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
}
