using System.Threading.Channels;
using LIM.Connector.Abstraction;
using LIM.Connector.Configuration;
using Microsoft.Extensions.Logging;

namespace LIM.Connector.Core;

/// <summary>One ordered consumer per instrument. Transport callbacks never wait for LIS calls or protocol ACKs.</summary>
public abstract class MessageHandlerBase : IMessageHandler
{
    protected readonly IHost Host;
    protected readonly ILogger Logger;
    protected readonly InstrumentOptions Instrument;
    protected readonly Guid ConsumerInstrumentId;
    protected readonly IInstrumentDataService Data;
    private readonly Channel<Func<Task>> _work = Channel.CreateUnbounded<Func<Task>>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
    private readonly Task _consumer;
    private int _sessionVersion;
    private int _processingVersion;
    public event EventHandler<string>? MessageReceived;
    public event EventHandler<string>? MessageSent;
    public event EventHandler<string>? Error;
    public event EventHandler<string>? Info;

    protected MessageHandlerBase(IHost host, ILogger logger, InstrumentOptions instrument, IInstrumentDataService data)
    {
        ArgumentNullException.ThrowIfNull(instrument);
        if (instrument.ConsumerInstrumentId == Guid.Empty)
            throw new ArgumentException("ConsumerInstrumentId must identify an installed instrument.", nameof(instrument));
        // The identity belongs to this handler for its entire lifetime, including queued operations.
        ConsumerInstrumentId = instrument.ConsumerInstrumentId;
        Host = host; Logger = logger; Instrument = instrument; Data = data;
        Host.Error += ProtocolError;
        Host.ConnectionClosed += ConnectionClosed;
        _consumer = Task.Run(ConsumeAsync);
    }

    protected bool Enqueue(Action action)
        => EnqueueAsync(() => { action(); return Task.CompletedTask; });
    protected bool EnqueueAsync(Func<Task> action)
    {
        var version = Volatile.Read(ref _sessionVersion);
        return _work.Writer.TryWrite(async () => { _processingVersion = version; await action().ConfigureAwait(false); });
    }
    private void ConnectionClosed(object? sender, EventArgs args) => Interlocked.Increment(ref _sessionVersion);
    protected bool IsCurrentSession => _processingVersion == Volatile.Read(ref _sessionVersion);
    protected void EnsureCurrentSession()
    {
        if (!IsCurrentSession) throw new IOException("Instrument session changed during message processing.");
    }
    protected void SendToHost(string message) { EnsureCurrentSession(); Host.SendMessage(message); }
    private void ProtocolError(object? sender, string message) => Enqueue(() => OnProtocolError(message));
    protected virtual void OnProtocolError(string message) => OnError(message);
    private async Task ConsumeAsync()
    {
        await foreach (var action in _work.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try { await action().ConfigureAwait(false); }
            catch (Exception ex) { Logger.LogError(ex, "Instrument message processing failed"); OnError(ex.Message); }
        }
    }
    protected void OnReceived(string value) => MessageReceived?.Invoke(this, value);
    protected void OnSent(string value) => MessageSent?.Invoke(this, value);
    protected void OnError(string value) { Logger.LogError("{Message}", value); Error?.Invoke(this, value); }
    protected void OnInfo(string value) { Logger.LogInformation("{Message}", value); Info?.Invoke(this, value); }
    protected void SaveRaw(string raw, string? remote = null) => Data.SaveMessage(ConsumerInstrumentId, remote ?? (Host.RemoteAddress ?? ""), raw);
    public Task DrainAsync(CancellationToken cancellationToken = default)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!Enqueue(() => done.TrySetResult(true))) return _consumer.WaitAsync(cancellationToken);
        return done.Task.WaitAsync(cancellationToken);
    }
    public virtual async ValueTask DisposeAsync()
    {
        Host.Error -= ProtocolError;
        Host.ConnectionClosed -= ConnectionClosed;
        _work.Writer.TryComplete();
        await _consumer.ConfigureAwait(false);
    }
}
