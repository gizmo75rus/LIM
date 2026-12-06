using Autofac;
using Autofac.Extensions.DependencyInjection;
using LIM.ConnectorHost.Configuration;
using LIM.ConnectorHost.Connectors;
using LIM.ConnectorHost.Data;
using LIM.ConnectorHost.Health;
using LIM.ConnectorHost.Messaging;
using LIM.ConnectorHost.Persistence;
using LIM.SharedKernel.Rebus;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Rebus.Bus;
using Rebus.Handlers;
using StackExchange.Redis;

namespace LIM.ConnectorHost.Extensions;

/// <summary>
/// Расширения для регистрации всех сервисов хоста в DI.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Регистрирует все сервисы LIM.ConnectorHost.
    /// </summary>
    public static IServiceCollection AddConnectorHost(this IServiceCollection services, IConfiguration configuration)
    {
        // Опции хоста
        services.Configure<ConnectorHostOptions>(configuration.GetSection("ConnectorHost"));

        // Redis
        var redisSection = configuration.GetSection("ConnectorHost:Redis");
        var redisConnectionString = redisSection.GetValue<string>("ConnectionString") ?? "localhost:6379";
        services.AddSingleton<IConnectionMultiplexer>(sp =>
        {
            var logger = sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<IConnectionMultiplexer>>();
            return ConnectionMultiplexer.Connect(redisConnectionString);
        });

        // Локальное хранилище
        services.AddSingleton<LocalConfigStore>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<ConnectorHostOptions>>().Value;
            return new LocalConfigStore(options.ConfigFile);
        });

        // Сервисы
        services.AddSingleton<IConnectorManager, ConnectorManager>();
        services.AddSingleton<InstrumentDataService>();
        services.AddSingleton<HostStatusPublisher>();
        services.AddSingleton<ResultForwarder>();

        // Health — интервалы читаем из конфигурации
        var heartbeatInterval = configuration.GetValue<int>("ConnectorHost:HeartbeatIntervalSeconds", 15);
        var statusInterval = configuration.GetValue<int>("ConnectorHost:StatusReportIntervalSeconds", 30);
        services.AddHostedService(sp => new HeartbeatService(
            sp.GetRequiredService<IConnectorManager>(),
            sp.GetRequiredService<HostStatusPublisher>(),
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<HeartbeatService>>(),
            heartbeatInterval));
        services.AddHostedService(sp => new StatusReportingService(
            sp.GetRequiredService<IConnectorManager>(),
            sp.GetRequiredService<HostStatusPublisher>(),
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<StatusReportingService>>(),
            statusInterval));

        // Rebus — настройка через Autofac
        services.AddAutofac();

        return services;
    }

    /// <summary>
    /// Регистрирует Autofac контейнер с Rebus-модулем и заменяет IServiceProvider.
    /// </summary>
    public static IServiceCollection AddAutofac(this IServiceCollection services)
    {
        var builder = new ContainerBuilder();

        // Забираем текущий IServiceCollection
        builder.Populate(services);

        // Rebus модуль из SharedKernel
        builder.RegisterModule(new AutofacRebusModule());

        // Регистрируем обработчики сообщений из этого проекта
        builder.RegisterAssemblyTypes(typeof(ConnectorManager).Assembly)
            .Where(t => typeof(IHandleMessages<>).IsAssignableFrom(t) && !t.IsAbstract)
            .AsImplementedInterfaces();

        var container = builder.Build();

        // Заменяем сервис провайдер на Autofac
        services.AddSingleton<IServiceProvider>(sp =>
        {
            var adapter = new AutofacServiceProvider(container);
            return adapter;
        });

        return services;
    }
}
