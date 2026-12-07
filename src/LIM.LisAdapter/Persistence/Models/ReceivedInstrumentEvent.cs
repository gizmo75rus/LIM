namespace LIM.LisAdapter.Persistence;

public sealed class ReceivedInstrumentEvent
{
    public Guid Id { get; set; }
    public Guid ConsumerInstrumentId { get; set; }
    public string Kind { get; set; } = "";
    public string TransportKey { get; set; } = "";
    public string Payload { get; set; } = "";
    public DateTimeOffset StoredAt { get; set; }
    public string ProcessingState { get; set; } = "Pending";
}
