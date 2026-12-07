using LIM.ConnectorHost.Configuration;
using LIM.SharedKernel.Messages;
using LIM.SharedKernel.Rebus;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Rebus.Activation;
using Rebus.Config;
using Rebus.Handlers;
using Rebus.Retry.Simple;

namespace LIM.ConnectorHost.Messaging;

/// <summary>Отсутствие брокера не блокирует восстановление локальных коннекторов.</summary>
public sealed class RebusLifecycleService(IServiceScopeFactory scopes, IConfiguration configuration, HostBus holder,
    ILogger<RebusLifecycleService> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.Run(() => RunAsync(stoppingToken), stoppingToken);
    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var activator = new BuiltinHandlerActivator();
                activator.Handle<OrderChanged>(message => HandleAsync<OrderChangedHandler, OrderChanged>(message));
                activator.Handle<AssignmentSnapshot>(message => HandleAsync<OrderChangedHandler, AssignmentSnapshot>(message));
                activator.Handle<ExportResultData>(message => HandleAsync<ExportResultHandler, ExportResultData>(message));
                activator.Handle<ApplyConnectorConfiguration>(message => HandleAsync<ConnectorCommandHandler, ApplyConnectorConfiguration>(message));
                activator.Handle<RemoveInstrument>(message => HandleAsync<ConnectorCommandHandler, RemoveInstrument>(message));
                activator.Handle<RestartInstrument>(message => HandleAsync<ConnectorCommandHandler, RestartInstrument>(message));
                var endpoint = RebusEndpoint.From(configuration.GetSection("ConnectorHost:RabbitMQConnection"));
                var bus = Configure.With(activator)
                    .Transport(t => holder.Delivery.Configure(t.UseRabbitMq(endpoint.ConnectionString, endpoint.Queue)).SetPublisherConfirms(true).PriorityQueue(10)
                        .ExchangeNames(endpoint.DirectExchange, endpoint.TopicExchange).Prefetch(1))
                    .Serialization(LimRebusSerialization.Configure)
                    .Options(o =>
                    {
                        o.SetNumberOfWorkers(0); o.SetMaxParallelism(1);
                        LimRebusSerialization.ConfigureTopics(o);
                        o.SimpleRetryStrategy(errorQueueAddress: endpoint.Queue + ".error", maxDeliveryAttempts: 5);
                    }).Start();
                await LimRebusSerialization.SubscribeAsync(bus, typeof(OrderChanged));
                await LimRebusSerialization.SubscribeAsync(bus, typeof(ExportResultData));
                holder.Set(bus);
                bus.Advanced.Workers.SetNumberOfWorkers(1);
                await Task.Delay(Timeout.Infinite, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception exception)
            {
                logger.LogError(exception, "Rebus unavailable; local connector operation and journal retained");
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
            }
            finally { holder.Set(null); }
        }
    }

    private async Task HandleAsync<THandler, T>(T message) where THandler : IHandleMessages<T>
    {
        await using var scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<THandler>().Handle(message);
    }
}
