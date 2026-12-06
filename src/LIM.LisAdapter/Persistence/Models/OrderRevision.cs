namespace LIM.LisAdapter.Persistence;

public sealed class OrderRevision
{
    public Guid OrderId { get; set; }
    public int Version { get; set; }
    public string Fingerprint { get; set; } = "";
    public Guid EventId { get; set; }
}
