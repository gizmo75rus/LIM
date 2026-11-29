using System;

namespace LIM.Connector.Events;

public class ChannelDataEventArgs : EventArgs
{
    public string Data { get; }

    public string RawData { get; }
    public string? RemoteAddress { get; }
    public long ConnectionId { get; }

    public ChannelDataEventArgs(string data, string rawData, string? remoteAddress = null, long connectionId = 0)
    {
        Data = data ?? throw new ArgumentNullException(nameof(data));
        RawData = rawData ?? throw new ArgumentNullException(nameof(rawData));
        RemoteAddress = remoteAddress;
        ConnectionId = connectionId;
    }
}
