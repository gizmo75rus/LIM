using System;
using System.Text;
using LIM.Connector.Events;

namespace LIM.Connector.Abstraction;

public interface ITransportChannel : IAsyncDisposable
{
    bool IsConnected { get; }
    string? RemoteAddress { get; }
    Encoding Encoding { get; }
    event EventHandler<ChannelDataEventArgs>? DataReceived;
    event EventHandler<ChannelDataEventArgs>? DataSent;

    event EventHandler<string>? Connected;
    event EventHandler<string>? Disconnected;
    
    void Disconnect();
    Task RunAsync(CancellationToken cancellationToken = default);
    ValueTask WriteAsync(string data, CancellationToken cancellationToken = default);
}
