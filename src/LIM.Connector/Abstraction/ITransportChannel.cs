using System;
using System.Text;
using LIM.Connector.Events;

namespace LIM.Connector.Abstraction;

public interface ITransportChannel : IAsyncDisposable
{
    bool IsConnected { get; }
    string? RemoteAddress { get; }
    Encoding Encoding { get; }
    /// <summary>Positive monotonically increasing physical connection identity, or zero while disconnected.</summary>
    long ConnectionId { get; }
    Guid SessionId => Guid.Empty;
    Guid GetSessionId(long connectionId) => connectionId == ConnectionId ? SessionId : Guid.Empty;
    event EventHandler<TransportDataEventArgs>? DataReceived;
    event EventHandler<TransportDataEventArgs>? DataSent;

    event EventHandler<string>? Connected;
    event EventHandler<string>? Disconnected;

    void Disconnect();
    /// <summary>Close only the matching peer; keep the server accept loop or client reconnect loop running.</summary>
    void AbortConnection(long? expectedConnectionId = null);
    Task RunAsync(CancellationToken cancellationToken = default);
    ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default, long? expectedConnectionId = null);
}
