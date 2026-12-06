using LIM.Connector.Abstraction;
using LIM.SharedKernel.Messages;
using Microsoft.Extensions.Logging;
using Rebus.Handlers;
using StackExchange.Redis;

namespace LIM.ConnectorHost.Messaging;

/// <summary>
/// Обработчик сообщений OrderChanged из RabbitMQ.
/// Сохраняет изменения назначений в Redis для доступа коннекторами.
/// </summary>
public class OrderChangedHandler : IHandleMessages<OrderChanged>
{
    private readonly IConnectionMultiplexer _redis;
    private readonly ILogger<OrderChangedHandler> _logger;

    public OrderChangedHandler(
        IConnectionMultiplexer redis,
        ILogger<OrderChangedHandler> logger)
    {
        _redis = redis;
        _logger = logger;
    }

    public async Task Handle(OrderChanged message)
    {
        _logger.LogInformation("Received OrderChanged for OrderId={OrderId}, Source={SourceId}, Cancelled={Cancelled}",
            message.Order.Id, message.SourceId, message.IsCancelled);

        // Валидация
        if (message.SchemaVersion < 1)
        {
            _logger.LogWarning("Unsupported schema version {Version} for OrderChanged", message.SchemaVersion);
            return;
        }

        // Сохраняем ConsumerInstrumentId из заказа
        var consumerInstrumentId = message.Order.ConsumerInstrumentId;

        if (message.IsCancelled)
        {
            _logger.LogInformation("Order {OrderId} cancelled, marking in Redis for instrument {InstrumentId}",
                message.Order.Id, consumerInstrumentId);
            // Помечаем заказ как отменённый в Redis
            try
            {
                var db = _redis.GetDatabase();
                var cancelledKey = $"cancelled:order:{message.Order.Id}";
                await db.StringSetAsync(cancelledKey, "1", TimeSpan.FromHours(24));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to mark order {OrderId} as cancelled", message.Order.Id);
            }
        }
        else
        {
            _logger.LogInformation("Order {OrderId} active for instrument {InstrumentId}, barcode={Barcode}",
                message.Order.Id, consumerInstrumentId, message.Order.Specimen.Barcode);
            // Коннекторы читают заказы через IInstrumentDataService.GetOrders из Redis
            // Нет необходимости в немедленной обработке — коннектор сам запросит при следующем цикле
        }

        await Task.CompletedTask;
    }
}
