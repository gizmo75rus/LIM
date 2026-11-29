using LIM.Connector.Abstraction;
using LIM.Connector.Events;
using Microsoft.Extensions.Logging;

namespace LIM.Connector.Behavior.Host;

public abstract class HostBase : IHost
{
    protected readonly ILogger Logger;
    protected readonly int MaxMessageLength;
    protected bool IsDisposed { get; private set; }
    public ITransportChannel Channel { get; }
    public string? RemoteAddress => Channel.RemoteAddress;
    public ChannelStatus Status { get; protected set; } = ChannelStatus.Idle;
    public event EventHandler<ChannelDataEventArgs>? MessageReceived;
    public event EventHandler? TransmissionCompleted;
    public event EventHandler? ConnectionClosed;
    public event EventHandler<string>? Error;

    protected HostBase(ITransportChannel channel, ILogger logger, int maxMessageLength)
    {
        Channel = channel;
        Logger = logger;
        MaxMessageLength = maxMessageLength;
        Channel.DataReceived += Receive;
        Channel.Connected += Connected;
        Channel.Disconnected += Disconnected;
    }

    private void Receive(object? sender, ChannelDataEventArgs e)
    {
        try { ReceiveData(e.Data); }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Protocol receive failed");
            Reset();
            Error?.Invoke(this, ex.Message);
            // A malformed stream must not poison a later message on this connection.
        }
    }
    private void Connected(object? sender, string e) { Reset(); OnConnected(); }
    private void Disconnected(object? sender, string e) { Reset(); ConnectionClosed?.Invoke(this, EventArgs.Empty); }
    protected virtual void OnConnected() { }
    protected virtual void Reset() => Status = ChannelStatus.Idle;
    protected abstract void ReceiveData(string data);
    protected void Publish(string message, string? raw = null) => MessageReceived?.Invoke(this, new ChannelDataEventArgs(message, raw ?? message));
    protected void Complete() => TransmissionCompleted?.Invoke(this, EventArgs.Empty);
    protected void ReportError(string message) => Error?.Invoke(this, message);
    protected void Write(string data) => Channel.WriteAsync(data).AsTask().GetAwaiter().GetResult();
    protected void Write(char controlCharacter) => Write(controlCharacter.ToString());
    public virtual void SendMessage(string message) => Write(message);
    public Task RunAsync(CancellationToken cancellationToken = default) => Channel.RunAsync(cancellationToken);
    public void Disconnect() => Channel.Disconnect();
    public virtual async ValueTask DisposeAsync()
    {
        if (IsDisposed) return;
        IsDisposed = true;
        Channel.DataReceived -= Receive;
        Channel.Connected -= Connected;
        Channel.Disconnected -= Disconnected;
        await Channel.DisposeAsync().ConfigureAwait(false);
    }
}
