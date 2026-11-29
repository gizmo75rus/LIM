using System.Text;
using LIM.Connector.Abstraction;
using LIM.Connector.Configuration;
using LIM.Connector.Events;
using Microsoft.Extensions.Logging;

namespace LIM.Connector.Behavior.MessageHandler;

public sealed class AstmMessage
{
    public List<string> Records { get; } = new();
    public List<string> RawData { get; } = new();
    public string RemoteAddress { get; set; } = "";
    public bool IsQuery => Records.Any(r => r.StartsWith("Q|", StringComparison.Ordinal));
    public bool IsResult => Records.Any(r => r.StartsWith("R|", StringComparison.Ordinal));
    public bool IsOrder => Records.Any(r => r.StartsWith("O|", StringComparison.Ordinal));
}

public abstract class AstmMessageHandlerBase : MessageHandlerBase
{
    private AstmMessage? _current;
    private readonly Queue<AstmMessage> _messages = new();
    private readonly StringBuilder _partialRecord = new();
    private readonly List<string> _partialRaw = new();
    private readonly int _maxMessageLength;
    private int _messageLength;
    protected IAstmHost AstmHost { get; }
    protected const char CR = '\r';

    protected AstmMessageHandlerBase(IAstmHost host, ILogger logger, InstrumentOptions instrument, IInstrumentDataService data, int maxMessageLength = 1024 * 1024)
        : base(host, logger, instrument, data)
    {
        _maxMessageLength = maxMessageLength;
        AstmHost = host;
        Host.MessageReceived += Receive;
        AstmHost.TransmissionCompleted += Completed;
        Host.ConnectionClosed += Closed;
    }

    private void Receive(object? sender, ChannelDataEventArgs e)
    {
        var remote = (Host.RemoteAddress ?? "");
        Enqueue(() =>
        {
            OnReceived(e.Data);
            try { ParseChunk(e.Data, e.RawData, remote); }
            catch { Clear(); throw; }
        });
    }
    protected virtual void ParseChunk(string data, string raw, string remote)
    {
        _partialRaw.Add(raw);
        foreach (var ch in data)
        {
            if (++_messageLength > _maxMessageLength) throw new FormatException("ASTM transmission exceeds configured limit.");
            if (ch != CR) { _partialRecord.Append(ch); continue; }
            var record = _partialRecord.ToString(); _partialRecord.Clear();
            if (record.Length == 0) continue;
            if (record.StartsWith("H|", StringComparison.Ordinal))
            {
                if (_current != null) throw new FormatException("ASTM header before message terminator.");
                _current = new AstmMessage { RemoteAddress = remote };
            }
            if (_current == null) throw new FormatException("ASTM record without header.");
            _current.Records.Add(record);
            foreach (var frame in _partialRaw) _current.RawData.Add(frame);
            if (!_current.RawData.Contains(raw)) _current.RawData.Add(raw);
            _partialRaw.Clear();
            if (record.StartsWith("L|", StringComparison.Ordinal)) { _messages.Enqueue(_current); _current = null; }
        }
    }
    private void Completed(object? sender, EventArgs e) => Enqueue(() =>
    {
        if (_current != null || _partialRecord.Length != 0) { Clear(); throw new FormatException("Incomplete ASTM message at EOT."); }
        try
        {
            while (_messages.TryDequeue(out var message))
            {
                if (message.IsResult) ProcessResultMessage(message);
                if (message.IsQuery) ProcessQueryMessage(message);
                if (message.IsOrder) ProcessOrderMessage(message);
            }
        }
        finally { Clear(); }
    });
    private void Closed(object? sender, EventArgs e) => Enqueue(Clear);
    private void Clear() { _current = null; _messages.Clear(); _partialRecord.Clear(); _partialRaw.Clear(); _messageLength = 0; }
    protected override void OnProtocolError(string message) { Clear(); base.OnProtocolError(message); }
    protected virtual void ProcessQueryMessage(AstmMessage message) { }
    protected virtual void ProcessOrderMessage(AstmMessage message) { }
    protected virtual void ProcessResultMessage(AstmMessage message)
    {
        foreach (var raw in message.RawData) SaveRaw(raw, message.RemoteAddress);
    }
    protected bool TrySendToAnalyzer(IEnumerable<string> records)
    {
        EnsureCurrentSession();
        if (!AstmHost.EstablishSendMode()) { OnError("Could not establish ASTM send mode."); return false; }
        try
        {
            foreach (var record in records) { SendToHost(record + CR); OnSent(record); }
            EnsureCurrentSession();
            AstmHost.StopSendMode();
            return true;
        }
        catch { if (IsCurrentSession) AstmHost.StopSendMode(); throw; }
    }
    public override async ValueTask DisposeAsync()
    {
        Host.MessageReceived -= Receive;
        AstmHost.TransmissionCompleted -= Completed;
        Host.ConnectionClosed -= Closed;
        await base.DisposeAsync().ConfigureAwait(false);
    }
}

public sealed class AstmMessageHandler : AstmMessageHandlerBase
{
    public AstmMessageHandler(IAstmHost host, ILogger<AstmMessageHandler> logger, InstrumentOptions instrument, IInstrumentDataService data, int maxMessageLength = 1024 * 1024)
        : base(host, logger, instrument, data, maxMessageLength) { }
}
