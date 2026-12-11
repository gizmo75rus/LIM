using LIM.LisAdapter.Application;
using LIM.SharedKernel.Messages;
using LIM.SharedKernel.Rebus;
using Microsoft.Extensions.Options;
using Rebus.Activation;
using Rebus.Bus;
using Rebus.Config;
using Rebus.Messages;
using Rebus.Pipeline;
using Rebus.Pipeline.Receive;
using Rebus.Retry.Simple;

namespace LIM.LisAdapter.Messaging;

public sealed class BrokerOptions
{
    public string ConnectionString { get; set; } = "";
    public string InputQueue { get; set; } = "lim.lis-adapter";
    public string RawInputQueue { get; set; } = "lim.lis-adapter.raw";
    public string ConnectorHostQueue { get; set; } = "lim.connector-host";
    public string TestConfigurationGatewayQueue { get; set; } = "lim.connection-manager-adapter";
    public string ExchangeName { get; set; } = "lim.direct";
    public string ExchangeTopicName { get; set; } = "lim.topic";
}

public sealed class AdapterBus
{
    private IBus? _bus;
    public RebusDeliveryTracker Delivery { get; } = new();
    private int _rawReady;
    public bool IsReady => Volatile.Read(ref _bus) is not null && Volatile.Read(ref _rawReady) == 1;
    public void SetRawReady(bool ready) => Volatile.Write(ref _rawReady, ready ? 1 : 0);
    public IBus Current => Volatile.Read(ref _bus) ?? throw new InvalidOperationException("Rebus пока не запущен.");
    public void Set(IBus? bus) => Volatile.Write(ref _bus, bus);
}

/// <summary>Две независимые очереди: результаты/QC и сырой обмен.</summary>
public sealed class RebusService(IServiceScopeFactory scopes, IOptions<BrokerOptions> options,
    AdapterBus holder, TimeProvider clock, ILogger<RebusService> logger) : BackgroundService
{
    // Configure.Start выполняет синхронное подключение: оно не должно блокировать старт HTTP.
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.WhenAll(
        Task.Run(() => RunAsync(false, stoppingToken), stoppingToken),
        Task.Run(() => RunAsync(true, stoppingToken), stoppingToken));

    private async Task RunAsync(bool raw, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var activator = new BuiltinHandlerActivator();
                if (raw) activator.Handle<RawInstrumentData>((_, context, message) => ReceiveAsync(message, context, ct));
                else
                {
                    activator.Handle<ReceivedTestResult>((_, context, message) => ReceiveAsync(message, context, ct));
                    activator.Handle<ReceivedQualityControlResult>((_, context, message) => ReceiveAsync(message, context, ct));
                    activator.Handle<ReceivedInstrumentMessage>((_, context, message) => ReceiveAsync(message, context, ct));
                    activator.Handle<ReceivedOrder>((_, context, message) => ReceiveAsync(message, context, ct));
                    activator.Handle<ProtocolRecordData>((_, context, message) => ReceiveAsync(message, context, ct));
                    activator.Handle<ExportDeliveryCompleted>((_, context, message) => ReceiveAsync(message, context, ct));
                    activator.Handle<InstrumentTestConfigurationResponse>(async (_, message) =>
                    {
                        await using var scope = scopes.CreateAsyncScope();
                        await scope.ServiceProvider.GetRequiredService<TestConfigurationService>().AcceptAsync(message, ct);
                    });
                    activator.Handle<AssignmentSnapshotRequested>(async (bus, message) =>
                    {
                        await using var scope = scopes.CreateAsyncScope();
                        await scope.ServiceProvider.GetRequiredService<AssignmentSnapshotService>().ReplyAsync(message, ct);
                    });
                }
                var settings = options.Value;
                var queue = raw ? settings.RawInputQueue : settings.InputQueue;
                var bus = Configure.With(activator)
                    .Transport(t => holder.Delivery.Configure(t.UseRabbitMq(settings.ConnectionString, queue))
                        .ExchangeNames(settings.ExchangeName, settings.ExchangeTopicName)
                        .SetPublisherConfirms(true).Prefetch(1)
                        .DefaultQueueOptions(q => { q.SetDurable(true); q.SetAutoDelete(false); }))
                    .Serialization(LimRebusSerialization.Configure)
                    .Options(o =>
                    {
                        LimRebusSerialization.ConfigureTopics(o);
                        o.SetNumberOfWorkers(0);
                        o.SetMaxParallelism(1);
                        o.SetWorkerShutdownTimeout(TimeSpan.FromSeconds(30));
                        o.SimpleRetryStrategy(errorQueueAddress: queue + ".error", maxDeliveryAttempts: 5);
                        o.Decorate<IPipeline>(c => new PipelineStepInjector(c.Get<IPipeline>())
                            .OnReceive(new IncomingArchiveStep(scopes, clock), PipelineRelativePosition.Before,
                                typeof(DeserializeIncomingMessageStep)));
                    }).Start();
                if (raw) await LimRebusSerialization.SubscribeAsync(bus, typeof(RawInstrumentData));
                else
                {
                    await LimRebusSerialization.SubscribeAsync(bus, typeof(ReceivedTestResult));
                    await LimRebusSerialization.SubscribeAsync(bus, typeof(ReceivedQualityControlResult));
                    holder.Set(bus);
                }
                bus.Advanced.Workers.SetNumberOfWorkers(1);
                if (raw) holder.SetRawReady(true);
                logger.LogInformation("Rebus запущен для очереди {Queue}", queue);
                await Task.Delay(Timeout.Infinite, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception exception)
            {
                logger.LogError(exception, "Ошибка запуска Rebus; повтор через 5 секунд");
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
            }
            finally { if (!raw) holder.Set(null); else holder.SetRawReady(false); }
        }
    }

    private async Task ReceiveAsync(object message, IMessageContext context, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ReceptionService>()
            .ReceiveAsync(message, IncomingArchiveStep.GetKey(context.TransportMessage), ct);
    }
}
