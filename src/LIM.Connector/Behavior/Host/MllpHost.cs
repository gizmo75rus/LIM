using System.Text;
using LIM.Connector.Abstraction;
using Microsoft.Extensions.Logging;

namespace LIM.Connector.Behavior.Host;

public sealed class MllpHost : HostBase
{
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
            if (ch == '\x0b') { _buffer.Clear(); _inFrame = true; _endSeen = false; continue; }
            if (!_inFrame) continue;
            if (_endSeen)
            {
                if (ch != '\r') throw new FormatException("MLLP terminator must be FS CR.");
                var message = _buffer.ToString();
                Reset();
                if (message.Length > 0) Publish(message, "\x0b" + message + "\x1c\r");
                continue;
            }
            if (ch == '\x1c') { _endSeen = true; continue; }
            _buffer.Append(ch);
            if (_buffer.Length > MaxMessageLength) throw new FormatException("MLLP message exceeds configured limit.");
        }
    }
    public override void SendMessage(string message)
    {
        if (!string.IsNullOrEmpty(message)) Write(message[0] == '\x0b' ? message : "\x0b" + message + "\x1c\r");
    }
}
