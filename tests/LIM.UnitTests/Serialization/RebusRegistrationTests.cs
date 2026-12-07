using Autofac;
using Autofac.Builder;
using Autofac.Extensions.DependencyInjection;
using LIM.ConnectionManagerAdapter.Services;
using LIM.ConnectorHost.Connectors;
using LIM.ConnectorHost.Extensions;
using LIM.ConnectorHost.Messaging;
using LIM.SharedKernel.Messages;
using LIM.SharedKernel.Rebus;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using Rebus.Bus;
using Rebus.Handlers;
using StackExchange.Redis;

namespace LIM.UnitTests.Serialization;

[Trait("Category", "Unit")]
public sealed class RebusRegistrationTests
{
    [Fact]
    public void ConnectorHost_ResolvesManagerHandlersAndHostedServicesFromOneContainer()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection().Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddConnectorHost(configuration);
        services.AddSingleton(Mock.Of<IConnectionMultiplexer>());
        var builder = new ContainerBuilder();
        builder.Populate(services);
        builder.RegisterModule(new AutofacRebusModule("ConnectorHost:RabbitMQConnection", typeof(OrderChangedHandler).Assembly));
        builder.RegisterInstance(Mock.Of<IBus>());
        using var container = builder.Build(ContainerBuildOptions.IgnoreStartableComponents);
        var manager = container.Resolve<IConnectorManager>();
        Assert.Contains(container.Resolve<IEnumerable<IHostedService>>(), service => ReferenceEquals(manager, service));
        Assert.IsType<OrderChangedHandler>(Assert.Single(container.Resolve<IEnumerable<IHandleMessages<OrderChanged>>>()));
    }

    [Fact]
    public async Task ManagementHandler_UsesTheSameCacheAsHttpServices()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<InstrumentStatusCache>();
        var builder = new ContainerBuilder();
        builder.Populate(services);
        builder.RegisterModule(new AutofacRebusModule("ConnectionManagerAdapter:RabbitMQConnection", typeof(HostStatusReportHandler).Assembly));
        builder.RegisterInstance(Mock.Of<IBus>());
        using var container = builder.Build(ContainerBuildOptions.IgnoreStartableComponents);
        var handler = Assert.Single(container.Resolve<IEnumerable<IHandleMessages<HostStatusReport>>>());
        await handler.Handle(new HostStatusReport
        {
            HostId = "host", Instruments = new[] { new InstrumentStatusData { ConsumerInstrumentId = Guid.NewGuid() } }
        });
        Assert.Single(container.Resolve<InstrumentStatusCache>().GetAll());
    }

    [Theory]
    [InlineData("", "%2F")]
    [InlineData("clinic/lab", "clinic%2Flab")]
    public void Endpoint_EscapesCredentialsAndPreservesVirtualHost(string vhost, string expectedPath)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["HostName"] = "localhost", ["UserName"] = "lab@user", ["Password"] = "p:a/ss",
            ["VirtualHost"] = vhost, ["Queue"] = "test"
        }).Build();
        var endpoint = RebusEndpoint.From(configuration);
        Assert.Equal($"amqp://lab%40user:p%3Aa%2Fss@localhost:5672/{expectedPath}", endpoint.ConnectionString);
    }
}
