using System.Collections.Concurrent;
using LIM.Connector.Abstraction;
using LIM.Connector.Events;

namespace LIM.UnitTests.Connector.TestDoubles;

internal sealed class TestHost : IAstmHost
{
    public TestTransportChannel Transport { get; } = new();
    public ITransportChannel Channel => Transport;
    public ChannelStatus Status { get; private set; } = ChannelStatus.Idle;
    public ConcurrentQueue<string> Sent { get; } = new();
    public int? FailAfter { get; set; }
    public event EventHandler<ChannelDataEventArgs>? MessageReceived;
    public event EventHandler? TransmissionCompleted;
    public event EventHandler? ConnectionClosed;
    public event EventHandler<string>? Error;
    public void Receive(string data) => MessageReceived?.Invoke(this, new ChannelDataEventArgs(data, data));
    public void Complete() => TransmissionCompleted?.Invoke(this, EventArgs.Empty);
    public void RaiseError(string message) => Error?.Invoke(this, message);
    public void Disconnect() { Transport.Disconnect(); ConnectionClosed?.Invoke(this, EventArgs.Empty); }
    public void SendMessage(string message)
    {
        if (FailAfter.HasValue && Sent.Count >= FailAfter) throw new IOException("Simulated send failure");
        Sent.Enqueue(message);
    }
    public bool EstablishSendMode() { Status = ChannelStatus.Sending; return true; }
    public void StopSendMode() => Status = ChannelStatus.Idle;
    public string? RemoteAddress => "127.0.0.1";
    public Task RunAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public ValueTask DisposeAsync() => Transport.DisposeAsync();
}
