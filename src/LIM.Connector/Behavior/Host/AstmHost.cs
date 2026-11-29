using System.Globalization;
using System.Text;
using LIM.Connector.Abstraction;
using LIM.Connector.Configuration;
using Microsoft.Extensions.Logging;

namespace LIM.Connector.Behavior.Host;

public class AstmHost : HostBase, IAstmHost
{
    private const char STX = '\u0002'; // 0x02 — начало кадра ASTM
    private const char ETX = '\u0003'; // 0x03 — конец последнего кадра сообщения
    protected const char EOT = '\u0004'; // 0x04 — завершение передачи
    protected const char ENQ = '\u0005'; // 0x05 — запрос режима передачи
    private const char ACK = '\u0006'; // 0x06 — положительное подтверждение
    private const char NAK = '\u0015'; // 0x15 — отрицательное подтверждение, запрос повтора
    private const char ETB = '\u0017'; // 0x17 — конец промежуточного кадра
    private const char CR = '\u000D'; // 0x0D — возврат каретки
    private const char LF = '\u000A'; // 0x0A — перевод строки, завершение кадра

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

    protected override void OnConnected() => Write(ACK);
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
                    if (ch is ACK or NAK) _ack?.TrySetResult(ch == ACK);
                    // Yield to the instrument when both sides request the line.
                    else if (ch == ENQ) { Reset(); BeginReceive(); }
                    continue;
                }
                if (ch == ENQ) { BeginReceive(); continue; }
                if (Status != ChannelStatus.Receiving) continue;
                _receiveTimer.Change(_options.ReceiveTimeout, Timeout.InfiniteTimeSpan);
                if (!_readingFrame && ch == EOT)
                {
                    if (_message.Length != 0) throw new FormatException("Incomplete ASTM intermediate frame sequence.");
                    Reset(); Complete(); continue;
                }
                if (ch == STX) { _readingFrame = true; _frame.Clear(); }
                if (!_readingFrame) continue;
                _frame.Append(ch);
                if (_frame.Length > MaxMessageLength) throw new FormatException("ASTM frame exceeds configured limit.");
                if (ch == LF) { AcceptFrame(_frame.ToString()); _frame.Clear(); _readingFrame = false; }
            }
        }
    }

    protected void BeginReceive()
    {
        Reset();
        Status = ChannelStatus.Receiving;
        _receiveTimer.Change(_options.ReceiveTimeout, Timeout.InfiniteTimeSpan);
        Write(ACK);
    }

    protected void ReceiveWithoutHandshake()
    {
        Reset();
        Status = ChannelStatus.Receiving;
        _receiveTimer.Change(_options.ReceiveTimeout, Timeout.InfiniteTimeSpan);
    }

    private void AcceptFrame(string frame)
    {
        if (frame.Length < 7 || frame[0] != STX || frame[^2] != CR || frame[^1] != LF
            || frame[^5] is not (ETX or ETB) || frame[1] is < '0' or > '7') { Write(NAK); return; }
        if (_options.ValidateChecksum && !string.Equals(Checksum(frame.Substring(1, frame.Length - 5), Channel.Encoding), frame.Substring(frame.Length - 4, 2), StringComparison.OrdinalIgnoreCase))
        { Write(NAK); return; }
        var number = frame[1] - '0';
        if (_lastReceivedFrame == number)
        {
            Write(frame == _lastFrame ? ACK : NAK);
            return;
        }
        if (_lastReceivedFrame >= 0 && number != (_lastReceivedFrame + 1) % 8) { Write(NAK); return; }
        _lastReceivedFrame = number;
        _lastFrame = frame;
        _message.Append(frame.Substring(2, frame.Length - 7));
        _raw.Append(frame);
        if (_message.Length > MaxMessageLength) throw new FormatException("ASTM message exceeds configured limit.");
        Write(ACK);
        if (frame[^5] == ETX)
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
                if (Exchange(ENQ.ToString(), ChannelStatus.Establishing)) { Status = ChannelStatus.Sending; return true; }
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
            var body = _sendFrame.ToString(CultureInfo.InvariantCulture) + message.Substring(offset, length) + (last ? ETX : ETB);
            var frame = $"{STX}{body}{Checksum(body, Channel.Encoding)}{CR}{LF}";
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
        try { if (Channel.IsConnected) Write(EOT); }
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
        Write(ENQ); Thread.Sleep(250); Write(EOT);
    }
}
