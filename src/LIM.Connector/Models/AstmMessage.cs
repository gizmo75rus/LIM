namespace LIM.Connector.Models;
public sealed class AstmMessage
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string? ExternalMessageId { get; set; }
    public LIM.SharedKernel.Messages.InstrumentMessageContext? Context { get; set; }
    public char FieldDelimiter { get; set; } = '|';
    public char RepeatDelimiter { get; set; } = '\\';
    public char ComponentDelimiter { get; set; } = '^';
    public char EscapeDelimiter { get; set; } = '&';
    public List<string> Records { get; } = new();
    public List<string> RawData { get; } = new();
    public string RemoteAddress { get; set; } = "";
    public long ConnectionId { get; set; }
    internal int ConnectionVersion { get; set; }
    public bool IsQuery => Records.Any(record => GetRecordType(record) == 'Q');
    public bool IsResult => Records.Any(record => GetRecordType(record) == 'R');
    public bool IsOrder => Records.Any(record => GetRecordType(record) == 'O');
    public static char GetRecordType(string record) => record.Length == 0 ? '\0' : char.ToUpperInvariant(record[0]);
}
