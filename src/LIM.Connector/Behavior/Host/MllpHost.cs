using System.Text;
using LIM.Connector.Abstraction;
using LIM.Connector.Core;
using Microsoft.Extensions.Logging;

namespace LIM.Connector.Behavior.Host;

public sealed class MllpHost : HostBase
{
    private const char VT = '\u000B'; // 0x0B — начало сообщения MLLP
    private const char FS = '\u001C'; // 0x1C — конец сообщения MLLP
    private const char CR = '\u000D'; // 0x0D — завершающий символ после FS

    private readonly StringBuilder _buffer = new();
    private bool _inFrame;
    private bool _endSeen;
    public MllpHost(ITransportChannel channel, ILogger<MllpHost> logger, int maxMessageLength = 1024 * 1024)
        : base(channel, logger, maxMessageLength) { }
    protected override void Reset() { base.Reset(); _buffer.Clear(); _inFrame = _endSeen = false; }
    protected override void ReceiveData(string data)
    {
        foreach (var ch in data)
        {
            if (ch == VT) { _buffer.Clear(); _inFrame = true; _endSeen = false; continue; }
            if (!_inFrame) continue;
            if (_endSeen)
            {
                if (ch != CR) throw new FormatException("MLLP terminator must be FS CR.");
                var message = _buffer.ToString();
                Reset();
                if (message.Length > 0) Publish(message, $"{VT}{message}{FS}{CR}");
                continue;
            }
            if (ch == FS) { _endSeen = true; continue; }
            _buffer.Append(ch);
            if (_buffer.Length > MaxMessageLength) throw new FormatException("MLLP message exceeds configured limit.");
        }
    }
    public override void SendMessage(string message)
    {
        if (!string.IsNullOrEmpty(message)) Write(message[0] == VT ? message : $"{VT}{message}{FS}{CR}");
    }
}
