namespace LIM.LisAdapter.Persistence;

public sealed class ReceivedQualityControlEntity
{
    public string TransportKey { get; set; } = "";
    public long Cursor { get; set; }
    public Guid Id { get; set; }
    public Guid ConsumerInstrumentId { get; set; }
    public string Payload { get; set; } = "";
    public DateTimeOffset StoredAt { get; set; }
    public string ProcessingState { get; set; } = "Pending";
}
