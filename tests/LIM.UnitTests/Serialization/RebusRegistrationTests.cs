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
    public void ConnectorHost_ResolvesManagerHandlersAndHostedServicesFromNativeContainer()
    {
        using var directory = new LIM.UnitTests.Connector.TestDoubles.TestDirectory();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectorHost:JournalDirectory"] = directory.File("journal"),
            ["ConnectorHost:ConfigFile"] = directory.File("config.json")
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddConnectorHost(configuration);
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        var manager = provider.GetRequiredService<IConnectorManager>();
        Assert.Contains(provider.GetServices<IHostedService>(), service => ReferenceEquals(manager, service));
        Assert.IsType<OrderChangedHandler>(provider.GetRequiredService<OrderChangedHandler>());
        Assert.IsType<ConnectorCommandHandler>(provider.GetRequiredService<ConnectorCommandHandler>());
        Assert.IsType<ExportResultHandler>(provider.GetRequiredService<ExportResultHandler>());
        Assert.IsType<LIM.ConnectorHost.Data.InstrumentDataService>(provider.GetRequiredService<IInstrumentDataService>());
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
