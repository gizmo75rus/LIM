using System.Collections.Concurrent;
using LIM.Connector.Abstraction;
using LIM.Connector.Events;
using LIM.Connector.Protocols.Astm;

namespace LIM.UnitTests.Connector.TestDoubles;

internal sealed class TestHost : IAstmHost
{
    public TestTransportChannel Transport { get; } = new();
    public ITransportChannel Channel => Transport;
    public ChannelStatus Status { get; private set; } = ChannelStatus.Idle;
    public AstmSessionState SessionState { get; private set; } = AstmSessionState.Neutral;
    public ConcurrentQueue<string> Sent { get; } = new();
    public int? FailAfter { get; set; }
    public AstmTransmissionStatus TransmissionOutcome { get; set; } = AstmTransmissionStatus.Completed;
    public event EventHandler<ChannelDataEventArgs>? MessageReceived;
    public event EventHandler<AstmSessionEndedEventArgs>? SessionEnded;
    public event EventHandler? LineAvailable;
    public event EventHandler? ConnectionClosed;
    public event EventHandler<string>? Error;
    public void Receive(string data) => MessageReceived?.Invoke(this, new ChannelDataEventArgs(data, data, RemoteAddress, Channel.ConnectionId));
    public void Complete(AstmSessionEndReason reason = AstmSessionEndReason.Completed)
    {
        SessionEnded?.Invoke(this, new AstmSessionEndedEventArgs(reason));
        LineAvailable?.Invoke(this, EventArgs.Empty);
    }
    public void MakeLineAvailable() => LineAvailable?.Invoke(this, EventArgs.Empty);
    public void RaiseError(string message) => Error?.Invoke(this, message);
    public void Disconnect() { Transport.Disconnect(); ConnectionClosed?.Invoke(this, EventArgs.Empty); }
    public void SendMessage(string message)
    {
        if (FailAfter.HasValue && Sent.Count >= FailAfter) throw new IOException("Simulated send failure");
        Sent.Enqueue(message);
    }
    public Task<AstmTransmissionResult> SendRecordsAsync(IEnumerable<string> records, CancellationToken cancellationToken = default, long? expectedConnectionId = null)
    {
        if (!Channel.IsConnected || (expectedConnectionId.HasValue && expectedConnectionId != Channel.ConnectionId)) return Task.FromResult(new AstmTransmissionResult(AstmTransmissionStatus.Busy, 0));
        if (TransmissionOutcome == AstmTransmissionStatus.Busy) return Task.FromResult(new AstmTransmissionResult(AstmTransmissionStatus.Busy, 0));
        var count = 0;
        foreach (var record in records)
        {
            if (cancellationToken.IsCancellationRequested) return Task.FromResult(new AstmTransmissionResult(AstmTransmissionStatus.Cancelled, count));
            try { SendMessage(record.EndsWith('\r') ? record : record + '\r'); count++; }
            catch (IOException ex) { return Task.FromResult(new AstmTransmissionResult(AstmTransmissionStatus.Failed, count, ex.Message)); }
        }
        return Task.FromResult(new AstmTransmissionResult(TransmissionOutcome, count));
    }
    public string? RemoteAddress => "127.0.0.1";
    public Task RunAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public ValueTask DisposeAsync() => Transport.DisposeAsync();
}
