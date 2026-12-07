namespace LIM.LisAdapter.Persistence;

public sealed class InboxMessage
{
    public string Key { get; set; } = "";
    public string Fingerprint { get; set; } = "";
    public DateTimeOffset StoredAt { get; set; }
}
