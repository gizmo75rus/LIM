using LIM.Connector.Abstraction;
using LIM.Connector.Configuration;
using LIM.Connector.Events;
using LIM.Connector.Protocols.Astm;
using LIM.Connector.Core;
using Microsoft.Extensions.Logging;

namespace LIM.Connector.Behavior.Host;

/// <summary>Transport adapter for the byte codec and the LIS01 computer-side session.</summary>
public class AstmHost : HostBase, IAstmHost
{
    private readonly AstmSession _session;
    private long _connectionId;
    public event EventHandler<AstmSessionEndedEventArgs>? SessionEnded;
    public event EventHandler? LineAvailable;
    public AstmSessionState SessionState => _session.State;
    public override ChannelStatus Status => SessionState switch
    {
        AstmSessionState.Disconnected or AstmSessionState.Disposed => ChannelStatus.Init,
        AstmSessionState.Receiving or AstmSessionState.WaitingForPeerEnquiry => ChannelStatus.Receiving,
        AstmSessionState.Establishing or AstmSessionState.WaitingAfterNak or AstmSessionState.Initializing => ChannelStatus.Establishing,
        AstmSessionState.WaitingForFrameReply => ChannelStatus.Sending,
        AstmSessionState.ReceiverInterruptHoldoff => ChannelStatus.Waiting,
        _ => ChannelStatus.Idle
    };

    public AstmHost(ITransportChannel channel, ILogger logger, AstmOptions? options = null, int maxMessageLength = 1024 * 1024)
        : this(channel, logger, options ?? new(), maxMessageLength, SystemAstmClock.Instance) { }

    internal AstmHost(ITransportChannel channel, ILogger logger, AstmOptions options, int maxMessageLength, IAstmClock clock)
        : base(Validate(channel, options, maxMessageLength), logger, maxMessageLength)
    {
        _session = new AstmSession(channel, options, maxMessageLength, clock);
        _session.RecordReceived += RecordReceived;
        _session.SessionEnded += Ended;
        _session.Error += ProtocolError;
        _session.LineAvailable += Available;
        if (channel.IsConnected) OnConnected();
    }
    private static ITransportChannel Validate(ITransportChannel channel, AstmOptions options, int maxMessageLength)
    {
        ArgumentNullException.ThrowIfNull(channel);
        options.Validate();
        if (maxMessageLength < 2) throw new ArgumentOutOfRangeException(nameof(maxMessageLength));
        return channel;
    }

    protected override void Reset() { /* Connection changes are serialized by AstmSession. */ }
    protected override void OnConnected()
    {
        _connectionId = Channel.ConnectionId;
        _session.Connect(_connectionId, RemoteAddress ?? "");
    }
    protected override void OnDisconnected() => _session.Disconnect(_connectionId);
    protected override void NotifyConnectionClosed() { /* Emitted after accepted record notifications, below. */ }
    protected override void ReceiveBytes(TransportDataEventArgs data) => _session.Receive(data.Data, data.ConnectionId);
    protected override void ReceiveData(string data) => throw new NotSupportedException("ASTM requires original transport bytes.");
    private void RecordReceived(object? sender, ChannelDataEventArgs data) => Publish(data.Data, data.RawData, data.RemoteAddress, data.ConnectionId);
    private void Ended(object? sender, AstmSessionEndedEventArgs args)
    {
        SessionEnded?.Invoke(this, args);
        if (args.Reason == AstmSessionEndReason.Disconnected) RaiseConnectionClosed();
    }
    private void Available(object? sender, EventArgs args) => LineAvailable?.Invoke(this, args);
    private void ProtocolError(object? sender, string message) { Logger.LogWarning("{Message}", message); ReportError(message); }

    public Task<AstmTransmissionResult> SendRecordsAsync(IEnumerable<string> records, CancellationToken cancellationToken = default, long? expectedConnectionId = null)
        => _session.SendRecordsAsync(records, cancellationToken, expectedConnectionId);

    // Compatibility for IHost callers. ASTM handlers use the cancellable batch API instead.
    public override void SendMessage(string message)
    {
        var result = SendRecordsAsync(new[] { message }).GetAwaiter().GetResult();
        if (result.Status != AstmTransmissionStatus.Completed) throw new IOException(result.Error ?? result.Status.ToString());
    }
    internal Task FlushAsync() => _session.FlushAsync();

    public override async ValueTask DisposeAsync()
    {
        if (IsDisposed) return;
        // Detach transport callbacks before disposing the actor and its deadlines.
        DetachTransport();
        try { await _session.DisposeAsync().ConfigureAwait(false); }
        finally
        {
            await base.DisposeAsync().ConfigureAwait(false);
            _session.RecordReceived -= RecordReceived;
            _session.SessionEnded -= Ended;
            _session.Error -= ProtocolError;
            _session.LineAvailable -= Available;
        }
    }
}
