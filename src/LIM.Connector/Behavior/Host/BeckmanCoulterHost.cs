using System.Text;
using LIM.Connector.Abstraction;
using LIM.Connector.Core;
using Microsoft.Extensions.Logging;

namespace LIM.Connector.Behavior.Host;

public sealed class BeckmanCoulterHost : HostBase
{
    private const char STX = '\u0002'; // 0x02 — начало сообщения Beckman Coulter
    private const char ETX = '\u0003'; // 0x03 — конец сообщения Beckman Coulter

    private readonly StringBuilder _buffer = new();
    private bool _inFrame;
    public BeckmanCoulterHost(ITransportChannel channel, ILogger<BeckmanCoulterHost> logger, int maxMessageLength = 1024 * 1024)
        : base(channel, logger, maxMessageLength) { }
    protected override void Reset() { base.Reset(); _buffer.Clear(); _inFrame = false; }
    protected override void ReceiveData(string data)
    {
        foreach (var ch in data)
        {
            if (ch == STX) { _buffer.Clear(); _inFrame = true; continue; }
            if (!_inFrame) continue;
            if (ch == ETX)
            {
                var message = _buffer.ToString();
                Reset();
                Publish(message, $"{STX}{message}{ETX}");
                continue;
            }
            _buffer.Append(ch);
            if (_buffer.Length > MaxMessageLength) throw new FormatException("AU480 frame exceeds configured limit.");
        }
    }
}
