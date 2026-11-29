using LIM.Connector.Events;

namespace LIM.Connector.Abstraction;

public interface IHost : IAsyncDisposable
{
    ITransportChannel Channel { get; }
    ChannelStatus Status { get; }
    string? RemoteAddress { get; }
    
    void Disconnect();
    void SendMessage(string message);
    Task RunAsync(CancellationToken cancellationToken = default);
    event EventHandler<ChannelDataEventArgs>? MessageReceived;
    event EventHandler? ConnectionClosed;
    event EventHandler<string>? Error;
}

/// <summary>ASTM-specific line negotiation, distinct from framing-only protocols such as MLLP.</summary>
public interface IAstmHost : IHost
{
    bool EstablishSendMode();
    void StopSendMode();
    event EventHandler? TransmissionCompleted;
}
