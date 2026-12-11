using LIM.SharedKernel.Messages;
using LIM.SharedKernel.Rebus;
using Rebus.Activation;
using Rebus.Config;
using Rebus.Retry.Simple;

namespace LIM.WebApp.Services;

/// <summary>Приём запросов через DMZ и доставка сохранённого ответа шлюзу.</summary>
public sealed class TestConfigurationMessagingService(IServiceScopeFactory scopes, IConfiguration configuration,
    ILogger<TestConfigurationMessagingService> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.Run(() => RunAsync(stoppingToken), stoppingToken);

    private async Task RunAsync(CancellationToken ct)
    {
        var section = configuration.GetSection("TestConfigurationMessaging");
        if (!section.GetValue<bool>("Enabled")) return;
        var gatewayQueue = section["GatewayQueue"] ?? "lim.connection-manager-adapter";
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var delivery = new RebusDeliveryTracker();
                using var activator = new BuiltinHandlerActivator();
                activator.Handle<InstrumentTestConfigurationRequest>(async (bus, request) =>
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var response = await scope.ServiceProvider.GetRequiredService<TestConfigurationRequestProcessor>().ProcessAsync(request, ct);
                    await delivery.SendAsync(bus, gatewayQueue, response, request.Id);
                });
                var endpoint = RebusEndpoint.From(section);
                var bus = Configure.With(activator)
                    .Transport(t => delivery.Configure(t.UseRabbitMq(endpoint.ConnectionString, endpoint.Queue))
                        .SetPublisherConfirms(true).ExchangeNames(endpoint.DirectExchange, endpoint.TopicExchange).Prefetch(1))
                    .Serialization(LimRebusSerialization.Configure)
                    .Options(o =>
                    {
                        o.SetNumberOfWorkers(1);
                        o.SetMaxParallelism(1);
                        LimRebusSerialization.ConfigureTopics(o);
                        o.SimpleRetryStrategy(errorQueueAddress: endpoint.Queue + ".error", maxDeliveryAttempts: 5);
                    }).Start();
                await Task.Delay(Timeout.Infinite, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                logger.LogError(ex, "Обмен конфигурациями тестов недоступен; повтор через 5 секунд");
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
            }
        }
    }
}
