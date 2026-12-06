namespace LIM.LisAdapter.Persistence;

/// <summary>Оригинальные байты и заголовки Rebus сохраняются до десериализации.</summary>
public sealed class IncomingTransportMessage
{
    public string Key { get; set; } = "";
    public string Headers { get; set; } = "";
    public byte[] Body { get; set; } = Array.Empty<byte>();
    public DateTimeOffset StoredAt { get; set; }
    public DateTimeOffset? ProcessedAt { get; set; }
    public string? LastError { get; set; }
}
