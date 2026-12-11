using LIM.SharedKernel.Messages;
using LIM.SharedKernel.Rebus;
using Microsoft.Extensions.Options;
using Rebus.Bus;
using Rebus.Handlers;

namespace LIM.ConnectionManagerAdapter.Services;

/// <summary>Передаёт команды и ответы между очередями менеджера и адаптера ЛИС.</summary>
public sealed class TestConfigurationForwarder(IBus bus, RebusDeliveryTracker delivery,
    IOptions<ConnectionManagerOptions> options) : IHandleMessages<InstrumentTestConfigurationRequest>,
    IHandleMessages<InstrumentTestConfigurationResponse>
{
    public Task Handle(InstrumentTestConfigurationRequest message) =>
        delivery.SendAsync(bus, options.Value.TestConfigurationManagerQueue, message, message.Id);

    public Task Handle(InstrumentTestConfigurationResponse message) =>
        delivery.SendAsync(bus, options.Value.TestConfigurationAdapterQueue, message, message.RequestId);
}
