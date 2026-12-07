using System.Reflection;
using Autofac;
using Microsoft.Extensions.Configuration;
using Rebus.Config;
using Rebus.Handlers;
using Rebus.Retry.Simple;
using Serilog;

namespace LIM.SharedKernel.Rebus;

/// <summary>Настройка Rebus в едином контейнере приложения.</summary>
public sealed class AutofacRebusModule(string sectionPath, params Assembly[] handlerAssemblies) : Autofac.Module
{
    protected override void Load(ContainerBuilder builder)
    {
        builder.RegisterType<RebusDeliveryTracker>().SingleInstance();
        builder.RegisterRebus((configure, context) =>
        {
            var section = context.Resolve<IConfiguration>().GetSection(sectionPath);
            var endpoint = RebusEndpoint.From(section);
            configure
                .Logging(l => l.Serilog(Log.ForContext<AutofacRebusModule>()))
                .Transport(t => context.Resolve<RebusDeliveryTracker>().Configure(t.UseRabbitMq(endpoint.ConnectionString, endpoint.Queue))
                    .SetPublisherConfirms(true).PriorityQueue(10).Prefetch(1)
                    .ClientConnectionName(endpoint.Queue)
                    .ExchangeNames(endpoint.DirectExchange, endpoint.TopicExchange)
                    .DefaultQueueOptions(q => { q.SetDurable(true); q.SetAutoDelete(false); }))
                .Serialization(LimRebusSerialization.Configure)
                .Events(e => e.BeforeMessageSent += (_, headers, message, _) =>
                {
                    if (message is RebusMessage { Priority: > 0 } prioritized)
                        headers["x-max-priority"] = prioritized.Priority.ToString(System.Globalization.CultureInfo.InvariantCulture);
                })
                .Options(o =>
                {
                    o.SetNumberOfWorkers(0); // Подписки создаёт сервис жизненного цикла до начала обработки.
                    o.SetMaxParallelism(1);
                    LimRebusSerialization.ConfigureTopics(o);
                    o.SimpleRetryStrategy(errorQueueAddress: endpoint.Queue + ".error", maxDeliveryAttempts: 5);
                });
            return configure;
        });

        builder.RegisterAssemblyTypes(handlerAssemblies)
            .Where(type => !type.IsAbstract)
            .AsClosedTypesOf(typeof(IHandleMessages<>))
            .InstancePerDependency();
    }
}

public sealed record RebusEndpoint(string ConnectionString, string Queue, string DirectExchange, string TopicExchange)
{
    public static RebusEndpoint From(IConfiguration section)
    {
        var queue = section["Queue"];
        if (string.IsNullOrWhiteSpace(queue)) throw new InvalidOperationException("Не задана входящая очередь Rebus.");
        var connection = section["ConnectionString"];
        if (string.IsNullOrWhiteSpace(connection))
        {
            var host = section["HostName"];
            var user = section["UserName"];
            var password = section["Password"];
            if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(user) || password is null)
                throw new InvalidOperationException("Не заданы параметры подключения RabbitMQ.");
            var port = section["Port"] ?? "5672";
            if (!int.TryParse(port, out var number) || number is < 1 or > 65535)
                throw new InvalidOperationException("Некорректный порт RabbitMQ.");
            if (host.Contains(':') && !host.StartsWith('[')) host = "[" + host + "]";
            var vhost = section["VirtualHost"];
            if (string.IsNullOrEmpty(vhost)) vhost = "/";
            connection = $"amqp://{Uri.EscapeDataString(user)}:{Uri.EscapeDataString(password)}@{host}:{number}/{Uri.EscapeDataString(vhost)}";
        }
        if (!Uri.TryCreate(connection, UriKind.Absolute, out var uri) || uri.Scheme is not ("amqp" or "amqps"))
            throw new InvalidOperationException("Некорректный URI RabbitMQ.");
        return new(connection, queue, section["ExchangeName"] ?? "lim.direct", section["ExchangeTopicName"] ?? "lim.topic");
    }
}
