using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LIM.LisAdapter.Persistence;
using LIM.SharedKernel.Messages;
using LIM.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace LIM.LisAdapter.Application;

public sealed class ReceptionService(AdapterDbContext db, TimeProvider clock, ILogger<ReceptionService> logger)
{
    public async Task ReceiveAsync(object message, string transportKey, CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(message, message.GetType(), JsonDefaults.Options);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
        var (kind, originalId) = message switch
        {
            ReceivedTestResult result => ("result", result.Id),
            ReceivedQualityControlResult qc => ("qc", qc.Id),
            RawInstrumentData raw => ("raw", raw.Id),
            ReceivedInstrumentMessage logical => (nameof(ReceivedInstrumentMessage), logical.Id),
            ReceivedOrder order => (nameof(ReceivedOrder), order.Id),
            ProtocolRecordData record => (nameof(ProtocolRecordData), record.Id),
            ExportDeliveryCompleted complete => (nameof(ExportDeliveryCompleted), complete.Id),
            _ => throw new ArgumentException("Неизвестный тип входящего сообщения.", nameof(message))
        };
        // При отсутствующем бизнес-ID сохраняем данные с ключом исходной доставки.
        var key = $"{kind}:{(originalId == Guid.Empty ? transportKey : originalId.ToString())}";
        var id = originalId == Guid.Empty
            ? new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(key)).AsSpan(0, 16)) : originalId;

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Сериализация записей обеспечивает порядок commit для курсора выдачи.
        await DatabaseLock.AcquireAsync(db, "reception-feed", ct);
        var previous = await db.Inbox.FindAsync(new object[] { key }, ct);
        if (previous is not null)
        {
            if (previous.Fingerprint != hash)
            {
                // Новые необязательные поля DTO не должны превращать повтор старого сообщения в конфликт.
                var storedPayload = await GetStoredPayloadAsync(kind, id, ct);
                var storedValue = storedPayload == null ? null : JsonSerializer.Deserialize(storedPayload, message.GetType(), JsonDefaults.Options);
                var normalized = storedValue == null ? null : JsonSerializer.Serialize(storedValue, message.GetType(), JsonDefaults.Options);
                if (normalized != payload)
                    throw new InvalidOperationException("Идентификатор сообщения повторно использован с другими данными; оригинал сохранён в incoming_messages.");
                previous.Fingerprint = hash;
                await db.SaveChangesAsync(ct);
            }
            await transaction.CommitAsync(ct);
            return;
        }

        var now = clock.GetUtcNow();
        switch (message)
        {
            case ReceivedTestResult result:
                var matchedOrder = await db.Orders
                    .FirstOrDefaultAsync(x => x.ConsumerInstrumentId == result.ConsumerInstrumentId &&
                        (x.Barcode == result.Barcode || (x.Barcode == null && string.IsNullOrEmpty(result.Barcode))), ct);

                if (matchedOrder is not null)
                {
                    logger.LogInformation("Result matched to order {OrderId} by barcode {Barcode}", matchedOrder.Id, result.Barcode);

                    // Валидация Research-маппинга по InstrumentTestCode
                    var research = await db.Researchs
                        .FirstOrDefaultAsync(r => r.ConsumerInstrumentId == result.ConsumerInstrumentId &&
                            r.Code == result.InstrumentTestCode, ct);

                    if (research is not null)
                    {
                        logger.LogInformation("Result matched to Research {ResearchId} by InstrumentTestCode {TestCode}",
                            research.Id, result.InstrumentTestCode);
                        db.TestResults.Add(new ReceivedTestResultEntity
                        {
                            Id = id, ConsumerInstrumentId = result.ConsumerInstrumentId, Payload = payload,
                            StoredAt = now, TransportKey = transportKey, OrderId = matchedOrder.Id,
                            ResearchId = research.Id,
                            AcceptedByLisAt = now,
                            ProcessingState = result.SchemaVersion == 1 ? "Accepted" : "UnsupportedSchema"
                        });
                    }
                    else
                    {
                        logger.LogWarning("No Research found for InstrumentTestCode '{TestCode}' on instrument {InstrumentId}",
                            result.InstrumentTestCode, result.ConsumerInstrumentId);
                        db.TestResults.Add(new ReceivedTestResultEntity
                        {
                            Id = id, ConsumerInstrumentId = result.ConsumerInstrumentId, Payload = payload,
                            StoredAt = now, TransportKey = transportKey, OrderId = matchedOrder.Id,
                            ResearchId = null,
                            AcceptedByLisAt = now,
                            ProcessingState = result.SchemaVersion == 1 ? "Accepted" : "UnsupportedSchema"
                        });
                    }
                }
                else
                {
                    logger.LogWarning("Result not matched to any order by barcode {Barcode} for instrument {InstrumentId}",
                        result.Barcode, result.ConsumerInstrumentId);
                    db.TestResults.Add(new ReceivedTestResultEntity
                    {
                        Id = id, ConsumerInstrumentId = result.ConsumerInstrumentId, Payload = payload,
                        StoredAt = now, TransportKey = transportKey, OrderId = null,
                        AcceptedByLisAt = null,
                        ProcessingState = result.SchemaVersion == 1 ? "Unmatched" : "UnsupportedSchema"
                    });
                }

                break;
            case ReceivedQualityControlResult qc:
                db.QualityControls.Add(new ReceivedQualityControlEntity
                {
                    Id = id, ConsumerInstrumentId = qc.ConsumerInstrumentId, Payload = payload,
                    StoredAt = now, TransportKey = transportKey,
                    ProcessingState = qc.SchemaVersion == 1 ? "Pending" : "UnsupportedSchema"
                });
                break;
            case RawInstrumentData raw:
                db.RawData.Add(new RawInstrumentDataEntity
                {
                    Id = id, ConsumerInstrumentId = raw.ConsumerInstrumentId, SessionId = raw.SessionId,
                    Profile = raw.Profile.HasValue ? (int)raw.Profile.Value : null,
                    SequenceNumber = raw.SequenceNumber, CapturedAt = raw.CapturedAt.ToUniversalTime(),
                    Direction = (int)raw.Direction, IsWriteAttempt = raw.IsWriteAttempt,
                    Payload = raw.Payload ?? Array.Empty<byte>(), TransportKey = transportKey
                });
                break;
            default:
                var instrumentId = message switch
                {
                    ReceivedInstrumentMessage logical => logical.Context.ConsumerInstrumentId,
                    ReceivedOrder order => order.Context.ConsumerInstrumentId,
                    ProtocolRecordData record => record.Context.ConsumerInstrumentId,
                    ExportDeliveryCompleted complete => complete.ConsumerInstrumentId,
                    _ => throw new InvalidOperationException()
                };
                db.InstrumentEvents.Add(new ReceivedInstrumentEvent
                {
                    Id = id, ConsumerInstrumentId = instrumentId, Kind = kind,
                    TransportKey = transportKey, Payload = payload, StoredAt = now,
                    ProcessingState = message is IVersionedMessage { SchemaVersion: not 1 } ? "UnsupportedSchema" : "Pending"
                });
                break;
        }
        db.Inbox.Add(new InboxMessage { Key = key, Fingerprint = hash, StoredAt = now });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private async Task<string?> GetStoredPayloadAsync(string kind, Guid id, CancellationToken ct)
    {
        if (kind == "result") return (await db.TestResults.SingleOrDefaultAsync(row => row.Id == id, ct))?.Payload;
        if (kind == "qc") return (await db.QualityControls.SingleOrDefaultAsync(row => row.Id == id, ct))?.Payload;
        if (kind == "raw")
        {
            var raw = await db.RawData.FindAsync(new object[] { id }, ct);
            if (raw == null) return null;
            var transport = await db.IncomingMessages.FindAsync(new object[] { raw.TransportKey }, ct);
            return transport == null ? null : Encoding.UTF8.GetString(transport.Body);
        }
        return (await db.InstrumentEvents.FindAsync(new object[] { kind, id }, ct))?.Payload;
    }
}
