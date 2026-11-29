using LIM.Connector.Abstraction;
using LIM.Connector.Events;
using Microsoft.Extensions.Logging;
using System.Text;

namespace LIM.Connector.Behavior.Host;

public abstract class HostBase : IHost
{
    protected readonly ILogger Logger;
    protected readonly int MaxMessageLength;
    protected bool IsDisposed { get; private set; }
    private Decoder _decoder;
    public ITransportChannel Channel { get; }
    public string? RemoteAddress => Channel.RemoteAddress;
    public virtual ChannelStatus Status => Channel.IsConnected ? ChannelStatus.Idle : ChannelStatus.Init;
    public event EventHandler<ChannelDataEventArgs>? MessageReceived;
    public event EventHandler? ConnectionClosed;
    public event EventHandler<string>? Error;

    protected HostBase(ITransportChannel channel, ILogger logger, int maxMessageLength)
    {
        Channel = channel;
        Logger = logger;
        MaxMessageLength = maxMessageLength;
        _decoder = channel.Encoding.GetDecoder();
        Channel.DataReceived += Receive;
        Channel.Connected += Connected;
        Channel.Disconnected += Disconnected;
    }

    private void Receive(object? sender, TransportDataEventArgs e)
    {
        try { ReceiveBytes(e); }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Protocol receive failed");
            Reset();
            Error?.Invoke(this, ex.Message);
            // A malformed stream must not poison a later message on this connection.
        }
    }
    private void Connected(object? sender, string e) { _decoder.Reset(); Reset(); OnConnected(); }
    private void Disconnected(object? sender, string e) { _decoder.Reset(); Reset(); OnDisconnected(); NotifyConnectionClosed(); }
    protected virtual void OnConnected() { }
    protected virtual void OnDisconnected() { }
    protected virtual void NotifyConnectionClosed() => RaiseConnectionClosed();
    protected void RaiseConnectionClosed() => ConnectionClosed?.Invoke(this, EventArgs.Empty);
    protected virtual void Reset() { }
    protected abstract void ReceiveData(string data);
    protected virtual void ReceiveBytes(TransportDataEventArgs data)
    {
        var chars = new char[Channel.Encoding.GetMaxCharCount(data.Data.Length)];
        var length = _decoder.GetChars(data.Data.Span, chars, false);
        if (length > 0) ReceiveData(new string(chars, 0, length));
    }
    protected void Publish(string message, string? raw = null, string? remoteAddress = null, long? connectionId = null) => MessageReceived?.Invoke(this, new ChannelDataEventArgs(message, raw ?? message, remoteAddress ?? RemoteAddress, connectionId ?? Channel.ConnectionId));
    protected void ReportError(string message) => Error?.Invoke(this, message);
    protected void Write(string data) => Channel.WriteAsync(Channel.Encoding.GetBytes(data)).AsTask().GetAwaiter().GetResult();
    protected void Write(char controlCharacter) => Write(controlCharacter.ToString());
    public virtual void SendMessage(string message) => Write(message);
    public Task RunAsync(CancellationToken cancellationToken = default) => Channel.RunAsync(cancellationToken);
    public void Disconnect() => Channel.Disconnect();
    protected void DetachTransport()
    {
        Channel.DataReceived -= Receive;
        Channel.Connected -= Connected;
        Channel.Disconnected -= Disconnected;
    }
    public virtual async ValueTask DisposeAsync()
    {
        if (IsDisposed) return;
        IsDisposed = true;
        DetachTransport();
        await Channel.DisposeAsync().ConfigureAwait(false);
    }
}
