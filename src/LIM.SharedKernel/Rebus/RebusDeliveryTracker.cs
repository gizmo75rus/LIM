using System.Collections.Concurrent;
using System.Text;
using Rebus.Bus;
using Rebus.Config;
using Rebus.Messages;

namespace LIM.SharedKernel.Rebus;

/// <summary>Publisher confirm не подтверждает маршрутизацию. Возврат mandatory-сообщения
/// должен оставлять локальный Outbox неподтверждённым.</summary>
public sealed class RebusDeliveryTracker
{
    private readonly ConcurrentDictionary<string, bool> _returned = new();

    public RabbitMqOptionsBuilder Configure(RabbitMqOptionsBuilder transport) => transport.Mandatory((_, returned) =>
    {
        returned.Headers.TryGetValue(Headers.MessageId, out var id);
        if (id != null && _returned.ContainsKey(id)) _returned[id] = true;
        else foreach (var pending in _returned.Keys) _returned[pending] = true; // Некоррелируемый возврат: безопасный повтор.
    });

    public async Task SendAsync(IBus bus, string queue, object message, Guid messageId)
    {
        var id = messageId.ToString();
        if (!_returned.TryAdd(id, false)) throw new InvalidOperationException("Message already being sent.");
        try
        {
            await bus.Advanced.Routing.Send(queue, message, new Dictionary<string, string> { [Headers.MessageId] = id });
            if (_returned[id]) throw new IOException("RabbitMQ returned an unroutable message; Outbox entry retained.");
        }
        finally { _returned.TryRemove(id, out _); }
    }
}
