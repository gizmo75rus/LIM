namespace LIM.LisAdapter.Persistence;

public sealed class OrderRevision
{
    public Guid OrderId { get; set; }
    public int Version { get; set; }
    public string Fingerprint { get; set; } = "";
    public Guid EventId { get; set; }
    public string Payload { get; set; } = "";
    public bool IsCancelled { get; set; }
    public bool IsCompleted { get; set; }
    public Guid ConsumerInstrumentId { get; set; }
    public string SourceId { get; set; } = "";
    public string Barcode { get; set; } = "";
    public Guid SpecimenId { get; set; }
}
