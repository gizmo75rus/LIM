using System.Text;
using System.Threading.Channels;
using LIM.Connector.Abstraction;
using LIM.Connector.Configuration;
using LIM.Connector.Events;
using static LIM.Connector.Protocols.Astm.AstmControlCharacters;

namespace LIM.Connector.Protocols.Astm;

/// <summary>
/// LIS01 computer-side state machine. Its mailbox serializes bytes, sends, cancellation and deadlines.
/// No command waits for a protocol reply; incoming bytes remain processable while a send is outstanding.
/// </summary>
internal sealed class AstmSession : IAsyncDisposable
{
    private enum Deadline { Establishment, FrameReply, Receive, NakDelay, Contention, Holdoff, Initialization }
    private sealed class Transmission
    {
        public byte[][] Records { get; }
        public CancellationToken Token { get; }
        public TaskCompletionSource<AstmTransmissionResult> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationTokenRegistration Cancellation;
        public int Confirmed;
        public int Offset;
        public int FrameLength;
        public int Attempts;
        public byte[] Frame = Array.Empty<byte>();
        public Transmission(byte[][] records, CancellationToken token) { Records = records; Token = token; }
    }

    private readonly ITransportChannel _channel;
    private readonly AstmOptions _options;
    private readonly IAstmClock _clock;
    private readonly int _maxRecordLength;
    private readonly Encoding _encoding;
    private readonly Channel<Func<ValueTask>> _mailbox = Channel.CreateUnbounded<Func<ValueTask>>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Task _loop;
    private readonly Channel<Action> _notifications = Channel.CreateUnbounded<Action>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Task _notificationLoop;
    private readonly List<Task> _deadlines = new();
    private CancellationTokenSource? _deadlineCancellation;
    private int _deadlineVersion;
    private volatile AstmSessionState _state = AstmSessionState.Disconnected;
    private long _physicalConnectionId;
    private long _connectionId;
    private string _remoteAddress = "";
    private Transmission? _transmission;
    private int _sendNumber;
    private int _lastReceiveNumber = -1;
    private byte[]? _lastReceiveFrame;
    private readonly List<byte> _frame = new();
    private readonly List<byte> _record = new();
    private readonly List<byte> _rawRecord = new();
    private bool _readingFrame;
    private bool _peerSentRecord;
    private TimeSpan? _holdoffUntil;
    private bool _disposed;

    public AstmSessionState State => _state;
    public event EventHandler<ChannelDataEventArgs>? RecordReceived;
    public event EventHandler<AstmSessionEndedEventArgs>? SessionEnded;
    public event EventHandler<string>? Error;
    public event EventHandler? LineAvailable;

    public AstmSession(ITransportChannel channel, AstmOptions options, int maxRecordLength, IAstmClock clock)
    {
        options.Validate();
        _channel = channel; _options = options.Snapshot(); _maxRecordLength = maxRecordLength; _clock = clock;
        _encoding = (Encoding)channel.Encoding.Clone();
        _encoding.EncoderFallback = EncoderFallback.ExceptionFallback;
        _encoding.DecoderFallback = DecoderFallback.ExceptionFallback;
        _loop = Task.Run(ConsumeAsync);
        _notificationLoop = Task.Run(NotifyAsync);
    }

    private bool Post(Func<ValueTask> command) => _mailbox.Writer.TryWrite(command);
    public void Connect(long id, string address)
    {
        Interlocked.Exchange(ref _physicalConnectionId, id);
        Post(() => ConnectedAsync(id, address));
    }
    public void Disconnect(long id)
    {
        Interlocked.CompareExchange(ref _physicalConnectionId, 0, id);
        Post(() => DisconnectedAsync(id));
    }
    public void Receive(ReadOnlyMemory<byte> data, long connectionId)
    {
        var owned = data.ToArray();
        Post(async () =>
        {
            if (_connectionId != connectionId || _physicalConnectionId != connectionId) return;
            foreach (var value in owned) await ReceiveByteAsync(value).ConfigureAwait(false);
        });
    }
    public Task FlushAsync()
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!Post(() => { Notify(() => done.TrySetResult(true)); return ValueTask.CompletedTask; })) return Task.WhenAll(_loop, _notificationLoop);
        return done.Task;
    }

    public Task<AstmTransmissionResult> SendRecordsAsync(IEnumerable<string> records, CancellationToken cancellationToken, long? expectedConnectionId = null)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(AstmSession));
        ArgumentNullException.ThrowIfNull(records);
        if (cancellationToken.IsCancellationRequested) return Task.FromResult(new AstmTransmissionResult(AstmTransmissionStatus.Cancelled, 0));
        var payloads = records.Select(record =>
        {
            ArgumentNullException.ThrowIfNull(record);
            var text = _options.Compatibility.RecordTermination == AstmRecordTermination.FrameEnd
                ? record.EndsWith(CR) ? record[..^1] : record
                : record.EndsWith(CR) ? record : record + CR;
            var bytes = _encoding.GetBytes(text);
            ValidateRecord(bytes);
            return bytes;
        }).ToArray();
        var request = new Transmission(payloads, cancellationToken);
        var connectionId = expectedConnectionId ?? Interlocked.Read(ref _physicalConnectionId);
        if (!Post(() => StartSendAsync(request, connectionId))) throw new ObjectDisposedException(nameof(AstmSession));
        return request.Completion.Task;
    }

    private async Task ConsumeAsync()
    {
        await foreach (var command in _mailbox.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try { await command().ConfigureAwait(false); }
            catch (Exception ex)
            {
                var cancelled = ex is OperationCanceledException && (_lifetime.IsCancellationRequested || _transmission?.Token.IsCancellationRequested == true);
                await AbortAsync(cancelled ? AstmTransmissionStatus.Cancelled : AstmTransmissionStatus.Failed,
                    cancelled ? AstmSessionEndReason.Cancelled : AstmSessionEndReason.Failed, ex.Message).ConfigureAwait(false);
            }
        }
    }

    private async ValueTask ConnectedAsync(long id, string address)
    {
        CancelDeadline();
        Finish(AstmTransmissionStatus.Failed, "Physical connection changed.");
        if (_connectionId != 0 && _connectionId != id) NotifyEnded(AstmSessionEndReason.Disconnected);
        ClearReceive(); _holdoffUntil = null; _peerSentRecord = false;
        _connectionId = id; _remoteAddress = address;
        if (_physicalConnectionId != id) { _state = AstmSessionState.Disconnected; return; }
        if (_options.Compatibility.ReceiveWithoutEnquiry)
        {
            _state = AstmSessionState.Receiving;
            ArmDeadline(Deadline.Receive, _options.ReceiveTimeout);
        }
        else if (_options.Compatibility.InitializeWithEnquiryAndEot)
        {
            _state = AstmSessionState.Initializing;
            await WriteControlAsync(ENQ).ConfigureAwait(false);
            ArmDeadline(Deadline.Initialization, _options.Compatibility.InitializationDelay);
        }
        else { _state = AstmSessionState.Neutral; NotifyAvailable(); }
    }
    private ValueTask DisconnectedAsync(long id)
    {
        if (id != _connectionId) return ValueTask.CompletedTask;
        CancelDeadline(); ClearReceive(); _holdoffUntil = null;
        Finish(AstmTransmissionStatus.Failed, "Physical connection closed.");
        _connectionId = 0;
        _state = AstmSessionState.Disconnected;
        NotifyEnded(AstmSessionEndReason.Disconnected);
        return ValueTask.CompletedTask;
    }

    private async ValueTask StartSendAsync(Transmission request, long connectionId)
    {
        if (request.Token.IsCancellationRequested)
        { request.Completion.TrySetResult(new(AstmTransmissionStatus.Cancelled, 0)); return; }
        if (_state != AstmSessionState.Neutral || _connectionId != connectionId || _physicalConnectionId != connectionId || !_channel.IsConnected)
        { request.Completion.TrySetResult(new(AstmTransmissionStatus.Busy, 0, "ASTM line is not available.")); return; }
        _transmission = request;
        request.Cancellation = request.Token.Register(() => Post(async () =>
        {
            if (ReferenceEquals(_transmission, request)) await AbortAsync(AstmTransmissionStatus.Cancelled, AstmSessionEndReason.Cancelled, "Transmission cancelled.").ConfigureAwait(false);
        }));
        if (request.Records.Length == 0)
        {
            if (_options.Compatibility.SendIdleAcknowledgment) await WriteControlAsync(ACK).ConfigureAwait(false);
            Finish(AstmTransmissionStatus.Completed);
            return;
        }
        _sendNumber = 1;
        await SendEnquiryAsync().ConfigureAwait(false);
    }
    private async ValueTask SendEnquiryAsync()
    {
        _state = AstmSessionState.Establishing;
        await WriteControlAsync(ENQ).ConfigureAwait(false);
        ArmDeadline(Deadline.Establishment, _options.EstablishmentTimeout);
    }

    private async ValueTask ReceiveByteAsync(byte value)
    {
        // KeepAlive is out-of-band only between frames. It neither acknowledges a frame nor
        // extends a protocol deadline. Inside a frame SYN remains a restricted payload byte.
        if (value == SYN && !_readingFrame && _options.Compatibility.KeepAliveMode != AstmKeepAliveMode.Disabled)
        {
            if (_options.Compatibility.KeepAliveMode == AstmKeepAliveMode.Echo
                && _state is not (AstmSessionState.Disconnected or AstmSessionState.Disposed))
                await WriteControlAsync(SYN).ConfigureAwait(false);
            return;
        }
        switch (_state)
        {
            case AstmSessionState.Neutral:
            case AstmSessionState.ReceiverInterruptHoldoff:
                if (value == ENQ) await BeginReceiveAsync().ConfigureAwait(false);
                break;
            case AstmSessionState.WaitingForPeerEnquiry:
                if (value == ENQ) await BeginReceiveAsync().ConfigureAwait(false);
                break;
            case AstmSessionState.WaitingAfterNak:
                if (value == ENQ)
                {
                    Finish(AstmTransmissionStatus.Interrupted, "Peer requested the line during ENQ backoff.");
                    await BeginReceiveAsync().ConfigureAwait(false);
                }
                break;
            case AstmSessionState.Establishing:
                if (value == ACK)
                {
                    CancelDeadline();
                    await SendNextFrameAsync().ConfigureAwait(false);
                }
                else if (value == NAK)
                {
                    _state = AstmSessionState.WaitingAfterNak;
                    ArmDeadline(Deadline.NakDelay, _options.NakRetryDelay);
                }
                else if (value == ENQ)
                {
                    Finish(AstmTransmissionStatus.Interrupted, "Instrument won line contention.");
                    _state = AstmSessionState.WaitingForPeerEnquiry;
                    ArmDeadline(Deadline.Contention, _options.ContentionTimeout);
                }
                break;
            case AstmSessionState.WaitingForFrameReply:
                if (value == ACK || value == EOT)
                    await FrameAcknowledgedAsync(value == EOT).ConfigureAwait(false);
                else if (_transmission!.Attempts >= _options.MaxFrameAttempts)
                    await AbortAsync(AstmTransmissionStatus.Failed, AstmSessionEndReason.Failed, "ASTM frame was not accepted in six or the configured smaller number of attempts.").ConfigureAwait(false);
                else await WriteFrameAsync().ConfigureAwait(false); // §8.5.1.2: any unexpected character is a NAK condition.
                break;
            case AstmSessionState.Receiving:
                await ReceiveFrameByteAsync(value).ConfigureAwait(false);
                break;
                // During a NAK backoff or vendor initialization the peer does not own the line yet.
        }
    }

    private async ValueTask BeginReceiveAsync()
    {
        CancelDeadline(); ClearReceive(); _peerSentRecord = false;
        _state = AstmSessionState.Receiving;
        await WriteControlAsync(ACK).ConfigureAwait(false);
        ArmDeadline(Deadline.Receive, _options.ReceiveTimeout);
    }

    private async ValueTask ReceiveFrameByteAsync(byte value)
    {
        if (value == EOT)
        {
            var incomplete = _record.Count != 0 || _readingFrame;
            CancelDeadline(); ClearReceive();
            if (_peerSentRecord) _holdoffUntil = null;
            EnterNeutralOrHoldoff();
            if (incomplete) NotifyError("EOT interrupted an incomplete ASTM record.");
            NotifyEnded(incomplete ? AstmSessionEndReason.Interrupted : AstmSessionEndReason.Completed); NotifyAvailable();
            return;
        }
        if (value == STX) { _readingFrame = true; _frame.Clear(); }
        if (!_readingFrame) return;
        _frame.Add(value);
        if (_frame.Count > _options.MaxFrameSize + AstmFrameCodec.OverheadLength)
        {
            _frame.Clear(); _readingFrame = false;
            await ReplyToFrameAsync(NAK).ConfigureAwait(false);
            return;
        }
        if (value != LF) return;
        var raw = _frame.ToArray(); _frame.Clear(); _readingFrame = false;
        if (!AstmFrameCodec.TryDecode(raw, _options.MaxFrameSize, _options.ValidateChecksum, out var frame, out _))
        { await ReplyToFrameAsync(NAK).ConfigureAwait(false); return; }
        if (_options.Compatibility.SingleFrameRecords && !frame!.IsFinal)
        { await ReplyToFrameAsync(NAK).ConfigureAwait(false); return; }
        if (frame!.Number == _lastReceiveNumber)
        {
            await ReplyToFrameAsync(_lastReceiveFrame!.AsSpan().SequenceEqual(frame.Raw) ? ACK : NAK).ConfigureAwait(false);
            return;
        }
        if (frame.Number != (_lastReceiveNumber < 0 ? 1 : (_lastReceiveNumber + 1) % 8)
            || _record.Count + frame.Payload.Length > _maxRecordLength)
        { await ReplyToFrameAsync(NAK).ConfigureAwait(false); return; }
        var assembled = frame.IsFinal ? _record.Concat(frame.Payload).ToArray() : null;
        string? recordText = null;
        if (assembled != null)
        {
            try
            {
                ValidateRecord(assembled);
                recordText = _encoding.GetString(assembled);
                // The logical handler sees the same CR-delimited records in every profile.
                // RawData and checksum always retain the original wire bytes.
                if (_options.Compatibility.RecordTermination == AstmRecordTermination.FrameEnd) recordText += CR;
            }
            catch (Exception ex) when (ex is FormatException or DecoderFallbackException)
            { await ReplyToFrameAsync(NAK).ConfigureAwait(false); return; }
        }
        _lastReceiveNumber = frame.Number; _lastReceiveFrame = frame.Raw;
        _record.AddRange(frame.Payload); _rawRecord.AddRange(frame.Raw);
        await ReplyToFrameAsync(ACK).ConfigureAwait(false);
        if (recordText != null)
        {
            _peerSentRecord = true;
            // Latin-1 preserves every raw wire byte for logging, independently of the payload's text encoding.
            var args = new ChannelDataEventArgs(recordText, Encoding.Latin1.GetString(_rawRecord.ToArray()), _remoteAddress, _connectionId);
            _record.Clear(); _rawRecord.Clear();
            Notify(() => RecordReceived?.Invoke(this, args));
        }
    }

    private void ValidateRecord(byte[] payload)
    {
        if (payload.Length < 2 || payload.Length > _maxRecordLength
            || (_options.Compatibility.SingleFrameRecords && payload.Length > _options.MaxFrameSize))
            throw new FormatException("ASTM record exceeds its configured length or single-frame limit.");
        if (_options.Compatibility.RecordTermination == AstmRecordTermination.FrameEnd)
        {
            if (payload.Contains((byte)CR)) throw new FormatException("Frame-end records must not contain CR.");
        }
        else if (payload[^1] != CR || (!_options.Compatibility.AllowMultipleRecordsPerMessage && payload.Count(value => value == CR) != 1))
            throw new FormatException("One LIS02 record ending in CR is required per LIS01 message.");
        foreach (var value in payload) if (AstmFrameCodec.IsRestricted(value)) throw new FormatException("Restricted LIS01 character in record.");
    }
    private async ValueTask ReplyToFrameAsync(char reply)
    {
        await WriteControlAsync(reply).ConfigureAwait(false);
        ArmDeadline(Deadline.Receive, _options.ReceiveTimeout); // Never extend this deadline on individual incoming bytes.
    }

    private async ValueTask SendNextFrameAsync()
    {
        var request = _transmission!;
        if (request.Token.IsCancellationRequested)
        { await AbortAsync(AstmTransmissionStatus.Cancelled, AstmSessionEndReason.Cancelled, "Transmission cancelled.").ConfigureAwait(false); return; }
        if (request.Confirmed == request.Records.Length)
        {
            await WriteControlAsync(EOT).ConfigureAwait(false);
            _state = AstmSessionState.Neutral;
            Finish(AstmTransmissionStatus.Completed);
            NotifyEnded(AstmSessionEndReason.Completed);
            NotifyAvailable();
            return;
        }
        var payload = request.Records[request.Confirmed];
        request.FrameLength = Math.Min(_options.MaxFrameSize, payload.Length - request.Offset);
        request.Frame = AstmFrameCodec.Encode(_sendNumber, payload.AsSpan(request.Offset, request.FrameLength), request.Offset + request.FrameLength == payload.Length);
        request.Attempts = 0;
        await WriteFrameAsync().ConfigureAwait(false);
    }
    private async ValueTask WriteFrameAsync()
    {
        var request = _transmission!;
        _state = AstmSessionState.WaitingForFrameReply;
        request.Attempts++;
        await WriteAsync(request.Frame).ConfigureAwait(false);
        ArmDeadline(Deadline.FrameReply, _options.AckTimeout);
    }
    private async ValueTask FrameAcknowledgedAsync(bool interrupt)
    {
        CancelDeadline();
        var request = _transmission!;
        request.Offset += request.FrameLength;
        _sendNumber = (_sendNumber + 1) % 8;
        if (request.Offset == request.Records[request.Confirmed].Length) { request.Confirmed++; request.Offset = 0; }
        if (interrupt)
        {
            await WriteControlAsync(EOT).ConfigureAwait(false);
            _holdoffUntil = _clock.Elapsed + _options.ReceiverInterruptDelay;
            EnterNeutralOrHoldoff();
            Finish(AstmTransmissionStatus.Interrupted, "Receiver requested interruption.");
            NotifyEnded(AstmSessionEndReason.Interrupted);
        }
        else await SendNextFrameAsync().ConfigureAwait(false);
    }

    private void ArmDeadline(Deadline kind, TimeSpan duration)
    {
        CancelDeadline();
        var version = _deadlineVersion;
        _deadlineCancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _deadlines.RemoveAll(task => task.IsCompleted);
        _deadlines.Add(WaitDeadlineAsync(kind, duration, version, _deadlineCancellation.Token));
    }
    private async Task WaitDeadlineAsync(Deadline kind, TimeSpan duration, int version, CancellationToken token)
    {
        try
        {
            await _clock.DelayAsync(duration, token).ConfigureAwait(false);
            Post(() => version == _deadlineVersion ? DeadlineExpiredAsync(kind) : ValueTask.CompletedTask);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }
    private void CancelDeadline()
    {
        _deadlineVersion++;
        _deadlineCancellation?.Cancel(); _deadlineCancellation?.Dispose(); _deadlineCancellation = null;
    }
    private async ValueTask DeadlineExpiredAsync(Deadline kind)
    {
        switch (kind)
        {
            case Deadline.NakDelay: await SendEnquiryAsync().ConfigureAwait(false); break;
            case Deadline.Initialization:
                await WriteControlAsync(EOT).ConfigureAwait(false); _state = AstmSessionState.Neutral; NotifyAvailable(); break;
            case Deadline.Holdoff: _holdoffUntil = null; _state = AstmSessionState.Neutral; NotifyAvailable(); break;
            case Deadline.Contention:
                _state = AstmSessionState.Neutral; NotifyError("ASTM contention timeout."); NotifyEnded(AstmSessionEndReason.TimedOut); NotifyAvailable(); break;
            case Deadline.Receive:
                ClearReceive(); EnterNeutralOrHoldoff();
                NotifyError("ASTM receive timeout."); NotifyEnded(AstmSessionEndReason.TimedOut); NotifyAvailable(); break;
            default:
                await AbortAsync(AstmTransmissionStatus.Failed, AstmSessionEndReason.TimedOut, "ASTM reply timeout.").ConfigureAwait(false); break;
        }
    }
    private void EnterNeutralOrHoldoff()
    {
        if (_holdoffUntil.HasValue && _holdoffUntil > _clock.Elapsed)
        {
            _state = AstmSessionState.ReceiverInterruptHoldoff;
            ArmDeadline(Deadline.Holdoff, _holdoffUntil.Value - _clock.Elapsed);
        }
        else { _holdoffUntil = null; _state = AstmSessionState.Neutral; }
    }
    private async ValueTask AbortAsync(AstmTransmissionStatus status, AstmSessionEndReason reason, string error)
    {
        CancelDeadline();
        if (_transmission != null && _physicalConnectionId == _connectionId && _channel.IsConnected && !_lifetime.IsCancellationRequested)
        {
            // Cancellation of the caller must not prevent the termination character from being sent.
            try { await WriteWithBudgetAsync(new[] { (byte)EOT }, _lifetime.Token).ConfigureAwait(false); }
            catch
            {
                // Without a delivered EOT the peer may still be receiving a partial frame. Close only
                // this physical connection; never send the next request into an uncertain session.
                try { _channel.AbortConnection(_connectionId); }
                catch { /* Cleanup failure cannot strand the caller's completion task. */ }
            }
        }
        Finish(status, error); ClearReceive();
        _state = _physicalConnectionId == _connectionId && _channel.IsConnected ? AstmSessionState.Neutral : AstmSessionState.Disconnected;
        if (!_lifetime.IsCancellationRequested) { NotifyError(error); NotifyEnded(reason); NotifyAvailable(); }
    }
    private void Finish(AstmTransmissionStatus status, string? error = null)
    {
        var request = _transmission; _transmission = null;
        if (request == null) return;
        request.Cancellation.Dispose();
        request.Completion.TrySetResult(new(status, request.Confirmed, error));
    }
    private void ClearReceive()
    {
        _frame.Clear(); _record.Clear(); _rawRecord.Clear(); _readingFrame = false;
        _lastReceiveNumber = -1; _lastReceiveFrame = null;
    }
    private async ValueTask WriteAsync(byte[] bytes)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, _transmission?.Token ?? default);
        await WriteWithBudgetAsync(bytes, linked.Token).ConfigureAwait(false);
    }
    private async ValueTask WriteWithBudgetAsync(byte[] bytes, CancellationToken cancellationToken)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var write = _channel.WriteAsync(bytes, budget.Token, _connectionId);
        if (write.IsCompleted) { await write.ConfigureAwait(false); return; }
        var operation = write.AsTask();
        var deadline = _clock.DelayAsync(_options.WriteTimeout, budget.Token);
        var expired = false;
        try
        {
            if (await Task.WhenAny(operation, deadline).ConfigureAwait(false) == deadline)
            {
                expired = !cancellationToken.IsCancellationRequested;
                budget.Cancel();
            }
            try { await operation.ConfigureAwait(false); }
            catch (OperationCanceledException) when (expired) { throw new IOException("ASTM network write timeout."); }
        }
        finally
        {
            budget.Cancel();
            try { await deadline.ConfigureAwait(false); }
            catch (OperationCanceledException) when (budget.IsCancellationRequested) { }
        }
    }
    private ValueTask WriteControlAsync(char value) => WriteAsync(new[] { (byte)value });
    private void Notify(Action callback)
    {
        _notifications.Writer.TryWrite(callback);
    }
    private async Task NotifyAsync()
    {
        await foreach (var callback in _notifications.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            // Ordered callbacks execute outside the protocol actor. An observer can never prevent
            // reception of the ACK it is awaiting or fault the session by throwing from an event.
            try { callback(); } catch { /* The application owns its observers. */ }
        }
    }
    private void NotifyError(string message) => Notify(() => Error?.Invoke(this, message));
    private void NotifyAvailable()
    {
        if (_state == AstmSessionState.Neutral) Notify(() => LineAvailable?.Invoke(this, EventArgs.Empty));
    }
    private void NotifyEnded(AstmSessionEndReason reason) => Notify(() => SessionEnded?.Invoke(this, new AstmSessionEndedEventArgs(reason)));

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        _lifetime.Cancel(); // Unblocks an in-flight socket write as well as every deadline.
        Post(() =>
        {
            CancelDeadline(); Finish(AstmTransmissionStatus.Cancelled, "Session disposed."); ClearReceive();
            _state = AstmSessionState.Disposed;
            return ValueTask.CompletedTask;
        });
        _mailbox.Writer.TryComplete();
        await _loop.ConfigureAwait(false);
        await Task.WhenAll(_deadlines).ConfigureAwait(false);
        _state = AstmSessionState.Disposed;
        _notifications.Writer.TryComplete();
        await _notificationLoop.ConfigureAwait(false);
        _lifetime.Dispose();
    }
}
