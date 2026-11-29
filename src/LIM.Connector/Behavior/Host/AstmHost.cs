using System.Globalization;
using System.Text;
using LIM.Connector.Abstraction;
using LIM.Connector.Configuration;
using Microsoft.Extensions.Logging;

namespace LIM.Connector.Behavior.Host;

public class AstmHost : HostBase, IAstmHost
{
    private readonly AstmOptions _options;
    private readonly object _gate = new();
    private readonly StringBuilder _frame = new();
    private readonly StringBuilder _message = new();
    private readonly StringBuilder _raw = new();
    private readonly Timer _receiveTimer;
    private TaskCompletionSource<bool>? _ack;
    private int _sendFrame = 1;
    private int _lastReceivedFrame = -1;
    private string? _lastFrame;
    private bool _readingFrame;

    public AstmHost(ITransportChannel channel, ILogger logger, AstmOptions? options = null, int maxMessageLength = 1024 * 1024)
        : base(channel, logger, maxMessageLength)
    {
        _options = options ?? new();
        if (_options.MaxFrameSize < 1 || _options.RetryCount < 0 || _options.AckTimeout <= TimeSpan.Zero || _options.ReceiveTimeout <= TimeSpan.Zero)
            throw new ArgumentException("Invalid ASTM options.", nameof(options));
        _receiveTimer = new Timer(_ =>
        {
            lock (_gate)
            {
                if (Status == ChannelStatus.Receiving) { Reset(); ReportError("ASTM receive timeout."); }
            }
        }, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    protected override void OnConnected() => Write("\x06");
    protected override void Reset()
    {
        lock (_gate)
        {
            _receiveTimer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _ack?.TrySetException(new IOException("ASTM session was interrupted."));
            _ack = null;
            _frame.Clear(); _message.Clear(); _raw.Clear();
            _readingFrame = false;
            _lastReceivedFrame = -1;
            _lastFrame = null;
            base.Reset();
        }
    }

    protected override void ReceiveData(string data)
    {
        lock (_gate)
        {
            foreach (var ch in data)
            {
                if (Status is ChannelStatus.Establishing or ChannelStatus.Sending)
                {
                    if (ch is '\x06' or '\x15') _ack?.TrySetResult(ch == '\x06');
                    // Yield to the instrument when both sides request the line.
                    else if (ch == '\x05') { Reset(); BeginReceive(); }
                    continue;
                }
                if (ch == '\x05') { BeginReceive(); continue; }
                if (Status != ChannelStatus.Receiving) continue;
                _receiveTimer.Change(_options.ReceiveTimeout, Timeout.InfiniteTimeSpan);
                if (!_readingFrame && ch == '\x04')
                {
                    if (_message.Length != 0) throw new FormatException("Incomplete ASTM intermediate frame sequence.");
                    Reset(); Complete(); continue;
                }
                if (ch == '\x02') { _readingFrame = true; _frame.Clear(); }
                if (!_readingFrame) continue;
                _frame.Append(ch);
                if (_frame.Length > MaxMessageLength) throw new FormatException("ASTM frame exceeds configured limit.");
                if (ch == '\n') { AcceptFrame(_frame.ToString()); _frame.Clear(); _readingFrame = false; }
            }
        }
    }

    protected void BeginReceive()
    {
        Reset();
        Status = ChannelStatus.Receiving;
        _receiveTimer.Change(_options.ReceiveTimeout, Timeout.InfiniteTimeSpan);
        Write("\x06");
    }

    protected void ReceiveWithoutHandshake()
    {
        Reset();
        Status = ChannelStatus.Receiving;
        _receiveTimer.Change(_options.ReceiveTimeout, Timeout.InfiniteTimeSpan);
    }

    private void AcceptFrame(string frame)
    {
        if (frame.Length < 7 || frame[0] != '\x02' || frame[^2] != '\r' || frame[^1] != '\n'
            || frame[^5] is not ('\x03' or '\x17') || frame[1] is < '0' or > '7') { Write("\x15"); return; }
        if (_options.ValidateChecksum && !string.Equals(Checksum(frame.Substring(1, frame.Length - 5), Channel.Encoding), frame.Substring(frame.Length - 4, 2), StringComparison.OrdinalIgnoreCase))
        { Write("\x15"); return; }
        var number = frame[1] - '0';
        if (_lastReceivedFrame == number)
        {
            Write(frame == _lastFrame ? "\x06" : "\x15");
            return;
        }
        if (_lastReceivedFrame >= 0 && number != (_lastReceivedFrame + 1) % 8) { Write("\x15"); return; }
        _lastReceivedFrame = number;
        _lastFrame = frame;
        _message.Append(frame.Substring(2, frame.Length - 7));
        _raw.Append(frame);
        if (_message.Length > MaxMessageLength) throw new FormatException("ASTM message exceeds configured limit.");
        Write("\x06");
        if (frame[^5] == '\x03')
        {
            var message = _message.ToString(); var raw = _raw.ToString();
            _message.Clear(); _raw.Clear();
            Publish(message, raw);
        }
    }

    public static string Checksum(string text, Encoding? encoding = null) => ((byte)((encoding ?? Encoding.ASCII).GetBytes(text).Sum(b => (int)b) % 256)).ToString("X2", CultureInfo.InvariantCulture);

    private bool Exchange(string value, ChannelStatus requiredStatus)
    {
        TaskCompletionSource<bool> ack;
        lock (_gate)
        {
            if (Status != requiredStatus) throw new IOException("ASTM session is not in the required send state.");
            ack = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _ack = ack; // Install the waiter before sending, including for immediate ACKs.
        }
        try
        {
            Write(value);
            return ack.Task.WaitAsync(_options.AckTimeout).GetAwaiter().GetResult();
        }
        finally { lock (_gate) { if (ReferenceEquals(_ack, ack)) _ack = null; } }
    }

    public bool EstablishSendMode()
    {
        lock (_gate)
        {
            if (Status != ChannelStatus.Idle || !Channel.IsConnected) return false;
            Status = ChannelStatus.Establishing;
            _sendFrame = 1;
        }
        try
        {
            for (var i = 0; i <= _options.RetryCount; i++)
            {
                if (Exchange("\x05", ChannelStatus.Establishing)) { Status = ChannelStatus.Sending; return true; }
            }
            StopSendMode(); return false;
        }
        catch { if (Status != ChannelStatus.Receiving) StopSendMode(); throw; }
    }

    public override void SendMessage(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var offset = 0;
        do
        {
            var length = Math.Min(_options.MaxFrameSize, message.Length - offset);
            var last = offset + length == message.Length;
            var body = _sendFrame.ToString(CultureInfo.InvariantCulture) + message.Substring(offset, length) + (last ? '\x03' : '\x17');
            var frame = "\x02" + body + Checksum(body, Channel.Encoding) + "\r\n";
            var sent = false;
            for (var i = 0; i <= _options.RetryCount && !sent; i++)
            {
                try { sent = Exchange(frame, ChannelStatus.Sending); }
                catch (TimeoutException) when (i < _options.RetryCount) { }
            }
            if (!sent) throw new IOException("ASTM retry limit reached.");
            _sendFrame = (_sendFrame + 1) % 8;
            offset += length;
        } while (offset < message.Length);
    }

    public void StopSendMode()
    {
        try { if (Channel.IsConnected) Write("\x04"); }
        finally { Reset(); }
    }

    public override async ValueTask DisposeAsync()
    {
        if (IsDisposed) return;
        Reset();
        await _receiveTimer.DisposeAsync().ConfigureAwait(false);
        await base.DisposeAsync().ConfigureAwait(false);
    }
}

public sealed class MiuraHost : AstmHost
{
    public MiuraHost(ITransportChannel channel, ILogger<MiuraHost> logger, AstmOptions? options = null, int maxMessageLength = 1024 * 1024)
        : base(channel, logger, options, maxMessageLength) { }
    protected override void OnConnected() => ReceiveWithoutHandshake();
}

public sealed class MetascanHost : AstmHost
{
    public MetascanHost(ITransportChannel channel, ILogger<MetascanHost> logger, AstmOptions? options = null, int maxMessageLength = 1024 * 1024)
        : base(channel, logger, options, maxMessageLength) { }
    protected override void OnConnected()
    {
        Write("\x05"); Thread.Sleep(250); Write("\x04");
    }
}
