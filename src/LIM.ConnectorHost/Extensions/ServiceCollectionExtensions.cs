using LIM.SharedKernel.Contracts;
using LIM.ConnectorHost.Configuration;
using LIM.ConnectorHost.Connectors;
using LIM.ConnectorHost.Data;
using LIM.ConnectorHost.Health;
using LIM.ConnectorHost.Messaging;
using LIM.ConnectorHost.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace LIM.ConnectorHost.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddConnectorHost(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<ConnectorHostOptions>(configuration.GetSection("ConnectorHost"));
        services.AddSingleton(sp => sp.GetRequiredService<IOptions<ConnectorHostOptions>>().Value);
        services.AddSingleton(sp => new LocalConfigStore(sp.GetRequiredService<ConnectorHostOptions>().ConfigFile));
        services.AddSingleton(sp => new InstrumentJournal(sp.GetRequiredService<ConnectorHostOptions>().JournalDirectory));
        services.AddSingleton(new Lazy<Task<IConnectionMultiplexer>>(async () =>
        {
            var options = ConfigurationOptions.Parse(configuration["ConnectorHost:Redis:ConnectionString"] ?? "localhost:6379");
            options.AbortOnConnectFail = false;
            return await ConnectionMultiplexer.ConnectAsync(options);
        }));
        services.AddSingleton<AssignmentStore>();
        services.AddSingleton<InstrumentDataService>();
        services.AddSingleton<IInstrumentDataService>(sp => sp.GetRequiredService<InstrumentDataService>());
        services.AddSingleton<ConnectorManager>();
        services.AddSingleton<IConnectorManager>(sp => sp.GetRequiredService<ConnectorManager>());
        services.AddSingleton<HostBus>();
        services.AddSingleton<HostStatusPublisher>();
        services.AddTransient<OrderChangedHandler>();
        services.AddTransient<ExportResultHandler>();
        services.AddTransient<ConnectorCommandHandler>();
        services.AddHostedService(sp => sp.GetRequiredService<ConnectorManager>());
        services.AddHostedService<RebusLifecycleService>();
        services.AddHostedService<JournalOutboxSender>();
        services.AddHostedService<ConnectorSupervisionService>();
        services.AddHostedService<AssignmentCacheMirrorService>();
        services.AddHostedService(sp => new HeartbeatService(
            sp.GetRequiredService<IConnectorManager>(), sp.GetRequiredService<HostStatusPublisher>(),
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<HeartbeatService>>(),
            configuration.GetValue("ConnectorHost:HeartbeatIntervalSeconds", 15)));
        services.AddHostedService(sp => new StatusReportingService(
            sp.GetRequiredService<IConnectorManager>(), sp.GetRequiredService<HostStatusPublisher>(),
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<StatusReportingService>>(),
            configuration.GetValue("ConnectorHost:StatusReportIntervalSeconds", 30)));
        return services;
    }
}
