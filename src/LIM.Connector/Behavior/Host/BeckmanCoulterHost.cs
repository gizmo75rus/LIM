using System.Text;
using LIM.Connector.Abstraction;
using Microsoft.Extensions.Logging;

namespace LIM.Connector.Behavior.Host;

public sealed class BeckmanCoulterHost : HostBase
{
    private readonly StringBuilder _buffer = new();
    private bool _inFrame;
    public BeckmanCoulterHost(ITransportChannel channel, ILogger<BeckmanCoulterHost> logger, int maxMessageLength = 1024 * 1024)
        : base(channel, logger, maxMessageLength) { }
    protected override void Reset() { base.Reset(); _buffer.Clear(); _inFrame = false; }
    protected override void ReceiveData(string data)
    {
        foreach (var ch in data)
        {
            if (ch == '\x02') { _buffer.Clear(); _inFrame = true; continue; }
            if (!_inFrame) continue;
            if (ch == '\x03')
            {
                var message = _buffer.ToString();
                Reset();
                Publish(message, "\x02" + message + "\x03");
                continue;
            }
            _buffer.Append(ch);
            if (_buffer.Length > MaxMessageLength) throw new FormatException("AU480 frame exceeds configured limit.");
        }
    }
}
