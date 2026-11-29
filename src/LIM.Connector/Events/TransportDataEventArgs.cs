namespace LIM.Connector.Events;

/// <summary>An owned copy of bytes from one physical TCP connection.</summary>
public sealed class TransportDataEventArgs : EventArgs
{
    public ReadOnlyMemory<byte> Data { get; }
    public long ConnectionId { get; }
    public TransportDataEventArgs(ReadOnlyMemory<byte> data, long connectionId)
    {
        Data = data.ToArray();
        ConnectionId = connectionId;
    }
}
