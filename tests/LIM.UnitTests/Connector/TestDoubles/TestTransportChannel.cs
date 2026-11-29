using System.Collections.Concurrent;
using LIM.Connector.Abstraction;
using LIM.Connector.Events;

namespace LIM.UnitTests.Connector.TestDoubles;

internal sealed class TestTransportChannel : ITransportChannel
{
    private long _connectionId = 1;
    public bool IsConnected { get; private set; } = true;
    public long ConnectionId => IsConnected ? _connectionId : 0;
    public string? RemoteAddress => IsConnected ? "127.0.0.1" : null;
    public System.Text.Encoding Encoding { get; init; } = System.Text.Encoding.ASCII;
    public ConcurrentQueue<string> Sent { get; } = new();
    public ConcurrentQueue<byte[]> SentBytes { get; } = new();
    public Action<string>? OnWrite { get; set; }
    public Action<ReadOnlyMemory<byte>>? OnWriteBytes { get; set; }
    public Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask>? WriteOverride { get; set; }
    public event EventHandler<TransportDataEventArgs>? DataReceived;
    public event EventHandler<TransportDataEventArgs>? DataSent;
    public event EventHandler<string>? Connected;
    public event EventHandler<string>? Disconnected;
    public void Receive(string data) => ReceiveBytes(Encoding.GetBytes(data));
    public void ReceiveBytes(ReadOnlyMemory<byte> data, long? connectionId = null) => DataReceived?.Invoke(this, new TransportDataEventArgs(data, connectionId ?? ConnectionId));
    public void Connect() { _connectionId++; IsConnected = true; Connected?.Invoke(this, RemoteAddress!); }
    public void Disconnect() { IsConnected = false; Disconnected?.Invoke(this, "Disconnected"); }
    public void AbortConnection(long? expectedConnectionId = null)
    {
        if (!expectedConnectionId.HasValue || expectedConnectionId == ConnectionId) Disconnect();
    }
    public Task RunAsync(CancellationToken cancellationToken = default) { Connect(); return Task.CompletedTask; }
    public ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default, long? expectedConnectionId = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsConnected || (expectedConnectionId.HasValue && expectedConnectionId != ConnectionId)) throw new IOException("Disconnected or replaced connection");
        if (WriteOverride != null) return WriteOverride(data, cancellationToken);
        var bytes = data.ToArray();
        var text = Encoding.GetString(bytes);
        Sent.Enqueue(text); SentBytes.Enqueue(bytes);
        OnWrite?.Invoke(text); OnWriteBytes?.Invoke(bytes);
        DataSent?.Invoke(this, new TransportDataEventArgs(bytes, ConnectionId));
        return ValueTask.CompletedTask;
    }
    public ValueTask DisposeAsync() { Disconnect(); return ValueTask.CompletedTask; }
}
