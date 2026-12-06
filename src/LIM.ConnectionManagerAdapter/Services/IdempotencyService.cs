using LIM.SharedKernel.Messages;
using Microsoft.Extensions.Logging;
using Rebus.Bus;
using StackExchange.Redis;

namespace LIM.ConnectionManagerAdapter.Services;

/// <summary>
/// Redis-based idempotency service.
/// Кэширует HTTP-ответы по idempotencyKey (TTL 24ч).
/// </summary>
public class IdempotencyService
{
    private readonly IConnectionMultiplexer _redis;
    private readonly ILogger<IdempotencyService> _logger;
    private readonly TimeSpan _responseTtl;

    public IdempotencyService(
        IConnectionMultiplexer redis,
        ILogger<IdempotencyService> logger,
        TimeSpan? responseTtl = null)
    {
        _redis = redis;
        _logger = logger;
        _responseTtl = responseTtl ?? TimeSpan.FromHours(24);
    }

    private IDatabase Database => _redis.GetDatabase();

    /// <summary>
    /// Проверяет, есть ли кэшированный ответ для данного ключа.
    /// </summary>
    public async Task<object?> GetResponseAsync(string idempotencyKey, CancellationToken ct = default)
    {
        var key = $"idempotency:response:{idempotencyKey}";
        var value = await Database.StringGetAsync(key);

        if (value.HasValue)
        {
            _logger.LogDebug("Idempotency cache hit for key {Key}", idempotencyKey);
            return System.Text.Json.JsonSerializer.Deserialize<object>(value.ToString());
        }

        return null;
    }

    /// <summary>
    /// Кэширует HTTP-ответ для данного ключа.
    /// </summary>
    public async Task CacheResponseAsync(string idempotencyKey, object response, CancellationToken ct = default)
    {
        var key = $"idempotency:response:{idempotencyKey}";
        var json = System.Text.Json.JsonSerializer.Serialize(response);

        await Database.StringSetAsync(key, json, _responseTtl);
        _logger.LogDebug("Cached response for idempotency key {Key}", idempotencyKey);
    }
}
