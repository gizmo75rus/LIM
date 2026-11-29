namespace LIM.Connector.Abstraction;

public enum ChannelStatus
{
    Init = 0,
    Idle = 1,
    Sending = 2,
    Receiving = 3,
    Establishing = 4,
    Waiting = 5
}
