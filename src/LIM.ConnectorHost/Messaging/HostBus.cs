using Rebus.Bus;
using LIM.SharedKernel.Rebus;

namespace LIM.ConnectorHost.Messaging;

public sealed class HostBus
{
    private IBus? _bus;
    public RebusDeliveryTracker Delivery { get; } = new();
    public IBus? Current => Volatile.Read(ref _bus);
    public void Set(IBus? bus) => Volatile.Write(ref _bus, bus);
}
