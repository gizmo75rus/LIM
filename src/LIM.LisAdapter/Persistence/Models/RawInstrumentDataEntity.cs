namespace LIM.LisAdapter.Persistence;

public sealed class RawInstrumentDataEntity
{
    public string TransportKey { get; set; } = "";
    public Guid Id { get; set; }
    public Guid ConsumerInstrumentId { get; set; }
    public Guid SessionId { get; set; }
    public int? Profile { get; set; }
    public long SequenceNumber { get; set; }
    public DateTimeOffset CapturedAt { get; set; }
    public int Direction { get; set; }
    public bool IsWriteAttempt { get; set; }
    public byte[] Payload { get; set; } = Array.Empty<byte>();
}
