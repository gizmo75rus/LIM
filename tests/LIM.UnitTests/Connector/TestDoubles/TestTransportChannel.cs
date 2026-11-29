using System.Collections.Concurrent;
using LIM.Connector.Abstraction;
using LIM.Connector.Events;

namespace LIM.UnitTests.Connector.TestDoubles;

internal sealed class TestTransportChannel : ITransportChannel
{
    public bool IsConnected { get; private set; } = true;
    public string? RemoteAddress => IsConnected ? "127.0.0.1" : null;
    public System.Text.Encoding Encoding { get; init; } = System.Text.Encoding.ASCII;
    public ConcurrentQueue<string> Sent { get; } = new();
    public Action<string>? OnWrite { get; set; }
    public event EventHandler<ChannelDataEventArgs>? DataReceived;
    public event EventHandler<ChannelDataEventArgs>? DataSent;
    public event EventHandler<string>? Connected;
    public event EventHandler<string>? Disconnected;
    public void Receive(string data) => DataReceived?.Invoke(this, new ChannelDataEventArgs(data, data));
    public void Connect() { IsConnected = true; Connected?.Invoke(this, RemoteAddress!); }
    public void Disconnect() { IsConnected = false; Disconnected?.Invoke(this, "Disconnected"); }
    public Task RunAsync(CancellationToken cancellationToken = default) { Connect(); return Task.CompletedTask; }
    public ValueTask WriteAsync(string data, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsConnected) throw new IOException("Disconnected");
        Sent.Enqueue(data);
        OnWrite?.Invoke(data);
        DataSent?.Invoke(this, new ChannelDataEventArgs(data, data));
        return ValueTask.CompletedTask;
    }
    public ValueTask DisposeAsync() { Disconnect(); return ValueTask.CompletedTask; }
}
