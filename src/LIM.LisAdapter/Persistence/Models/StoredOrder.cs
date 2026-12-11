namespace LIM.LisAdapter.Persistence;

public sealed class StoredOrder
{
    public Guid Id { get; set; }
    public Guid ConsumerInstrumentId { get; set; }
    public string SourceId { get; set; } = "";
    public int Version { get; set; }
    public bool IsCancelled { get; set; }
    public bool IsCompleted { get; set; }
    public string? Barcode { get; set; }
    public Guid SpecimenId { get; set; }
    public string Payload { get; set; } = "";
}
