using System.Text.Json;
using LIM.Connector.Abstraction;
using LIM.Connector.Models;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace LIM.ConnectorHost.Data;

/// <summary>
/// Реализация IInstrumentDataService на основе Redis.
/// Обеспечивает хранение заказов, результатов и сообщений для коннекторов.
/// </summary>
public class InstrumentDataService : IInstrumentDataService
{
    private readonly IConnectionMultiplexer _redis;
    private readonly ILogger<InstrumentDataService> _logger;

    public InstrumentDataService(
        IConnectionMultiplexer redis,
        ILogger<InstrumentDataService> logger)
    {
        _redis = redis;
        _logger = logger;
    }

    private IDatabase Database => _redis.GetDatabase();

    public IReadOnlyList<LIM.Connector.Models.Order> GetOrders(Guid consumerInstrumentId, string? barcode = null)
    {
        try
        {
            var db = Database;
            var key = $"orders:{consumerInstrumentId}";

            if (barcode != null)
            {
                //TODO fix it
                // var raw = db.HashGetString(key, barcode);
                // if (raw == null) return [];
                // return [DeserializeOrder(raw)];
            }

            var entries = db.HashGetAll(key);
            if (entries.Length == 0) return [];

            return entries.Select(e => DeserializeOrder(e.Value)).ToList().AsReadOnly();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting orders for {InstrumentId}", consumerInstrumentId);
            throw;
        }
    }

    public bool LinkOrder(LIM.Connector.Models.Order order)
    {
        try
        {
            var key = $"orders:{order.ConsumerInstrumentId}";
            var linkKey = $"linked:{order.ConsumerInstrumentId}:{order.Barcode}";
            return Database.StringSet(linkKey, "1", TimeSpan.FromHours(24), When.NotExists);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error linking order {Barcode}", order.Barcode);
            throw;
        }
    }

    public void SaveCheckpoint(Guid consumerInstrumentId, MessageCheckpoint checkpoint)
    {
        try
        {
            var key = $"checkpoints:{consumerInstrumentId}";
            var db = Database;
            db.HashSet(key, "lastMessageId", checkpoint.MessageId.ToString());
            db.HashSet(key, "lastRecordNumber", checkpoint.RecordNumber.ToString());
            db.HashSet(key, "timestamp", DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString());
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error saving checkpoint for {InstrumentId}", consumerInstrumentId);
            throw;
        }
    }

    public IReadOnlyList<TaskResult> GetResultsForExport(Guid consumerInstrumentId)
    {
        try
        {
            var key = $"results:{consumerInstrumentId}";
            var db = Database;
            var values = db.ListRange(key);

            if (values.Length == 0) return [];

            return values.Select(v => DeserializeResult(v)).ToList().AsReadOnly();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting results for {InstrumentId}", consumerInstrumentId);
            throw;
        }
    }

    public void MarkExported(Guid consumerInstrumentId, IReadOnlyCollection<int> resultIds)
    {
        try
        {
            var key = $"results:{consumerInstrumentId}";
            var db = Database;

            foreach (var id in resultIds)
            {
                //TODO fix it
                // var index = db.ListFind(key, SerializeResultId(id));
                // if (index != null)
                // {
                //     db.ListRemove(key, index.Value, 1);
                // }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error marking results as exported for {InstrumentId}", consumerInstrumentId);
            throw;
        }
    }

    public void SaveMessage(Guid consumerInstrumentId, string remoteAddress, string rawMessage)
    {
        try
        {
            var key = $"inbox:{consumerInstrumentId}";
            Database.ListRightPush(key, JsonSerializer.Serialize(new
            {
                remoteAddress,
                rawMessage,
                timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            }));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error saving message for {InstrumentId}", consumerInstrumentId);
            throw;
        }
    }

    public void SaveResult(Guid consumerInstrumentId, InstrumentResult result)
    {
        try
        {
            var key = $"results:{consumerInstrumentId}";
            var entry = new
            {
                result.Barcode,
                result.TestCode,
                result.Value,
                result.ValueType,
                result.Units,
                result.ReferenceRange,
                result.AbnormalFlag,
                result.ObservationTime,
                result.RawMessage
            };
            Database.ListRightPush(key, JsonSerializer.Serialize(entry));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error saving result for {InstrumentId}", consumerInstrumentId);
            throw;
        }
    }

    public void SaveQualityControl(Guid consumerInstrumentId, QualityControlResult result)
    {
        try
        {
            var key = $"qc:{consumerInstrumentId}";
            var entry = new
            {
                result.ObservationTime,
                result.Barcode,
                result.LotNumber,
                result.TestCode,
                result.Value,
                result.Mean,
                result.StandardDeviation,
                result.Units,
                result.Flag,
                result.Rule,
                result.Details,
                result.RawMessage
            };
            Database.ListRightPush(key, JsonSerializer.Serialize(entry));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error saving QC result for {InstrumentId}", consumerInstrumentId);
            throw;
        }
    }

    private LIM.Connector.Models.Order DeserializeOrder(RedisValue value)
    {
        if (value.IsNullOrEmpty) throw new InvalidOperationException("Redis value is null or empty");
        return JsonSerializer.Deserialize<LIM.Connector.Models.Order>(value.ToString())!
            ?? throw new InvalidOperationException($"Failed to deserialize order from Redis value: {value}");
    }

    private TaskResult DeserializeResult(RedisValue value)
    {
        if (value.IsNullOrEmpty) throw new InvalidOperationException("Redis value is null or empty");
        return JsonSerializer.Deserialize<TaskResult>(value.ToString())!
            ?? throw new InvalidOperationException($"Failed to deserialize result from Redis value: {value}");
    }

    private static string SerializeResultId(int id)
    {
        return id.ToString();
    }
}
