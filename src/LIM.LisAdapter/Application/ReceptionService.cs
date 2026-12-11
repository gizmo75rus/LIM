using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LIM.LisAdapter.Persistence;
using LIM.SharedKernel.Messages;
using LIM.SharedKernel.Contracts;
using LIM.LisAdapter.Api;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LIM.LisAdapter.Application;

public sealed class ReceptionService(AdapterDbContext db, TimeProvider clock, ILogger<ReceptionService> logger,
    IOptions<AdapterApiOptions>? api = null)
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
                var entity = new ReceivedTestResultEntity
                {
                    Id = id, ConsumerInstrumentId = result.ConsumerInstrumentId, Payload = payload,
                    StoredAt = now, TransportKey = transportKey
                };
                await MatchResultAsync(entity, result, ct);
                db.TestResults.Add(entity);
                AddMatchChange(entity);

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

    public async Task<bool> RematchAsync(Guid resultId, IReadOnlyList<Guid> allowedInstruments, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await DatabaseLock.AcquireAsync(db, "reception-feed", ct);
        var entity = await db.TestResults.SingleOrDefaultAsync(x => x.Id == resultId && allowedInstruments.Contains(x.ConsumerInstrumentId), ct);
        if (entity is null) return false;
        if (entity.ProcessingState == "Matched" || entity.ProcessingState == "UnsupportedSchema")
        {
            await transaction.CommitAsync(ct);
            return true;
        }
        var result = JsonSerializer.Deserialize<ReceivedTestResult>(entity.Payload, JsonDefaults.Options)
            ?? throw new InvalidOperationException("Некорректные сохранённые данные результата.");
        var previousState = entity.ProcessingState;
        var previousReason = entity.MatchReason;
        await MatchResultAsync(entity, result, ct);
        if (previousState != entity.ProcessingState || previousReason != entity.MatchReason)
            AddMatchChange(entity);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    public async Task<string> MatchManuallyAsync(Guid resultId, ManualResultMatchRequest request,
        IReadOnlyList<Guid> allowedInstruments, CancellationToken ct)
    {
        if (request.OrderId == Guid.Empty || request.OrderVersion < 1 || request.OrderedTestId == Guid.Empty) return "Invalid";
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await DatabaseLock.AcquireAsync(db, "reception-feed", ct);
        var entity = await db.TestResults.SingleOrDefaultAsync(x => x.Id == resultId && allowedInstruments.Contains(x.ConsumerInstrumentId), ct);
        if (entity is null) return "NotFound";
        if (entity.ProcessingState == "Matched")
            return entity.OrderId == request.OrderId && entity.OrderVersion == request.OrderVersion && entity.OrderedTestId == request.OrderedTestId
                ? "Matched" : "Conflict";
        if (entity.ProcessingState == "UnsupportedSchema") return "Conflict";
        await DatabaseLock.AcquireAsync(db, $"instrument-orders:{entity.ConsumerInstrumentId}", ct);
        var source = api?.Value.SourceId;
        var revision = await db.OrderRevisions.AsNoTracking().SingleOrDefaultAsync(x => x.OrderId == request.OrderId &&
            x.Version == request.OrderVersion && x.ConsumerInstrumentId == entity.ConsumerInstrumentId &&
            (source == null || x.SourceId == source), ct);
        if (revision is null || revision.IsCancelled || revision.IsCompleted || string.IsNullOrEmpty(revision.Payload)) return "Invalid";
        var order = JsonSerializer.Deserialize<OrderData>(revision.Payload, JsonDefaults.Options);
        var result = JsonSerializer.Deserialize<ReceivedTestResult>(entity.Payload, JsonDefaults.Options);
        var test = order?.Tests.SingleOrDefault(x => x.Id == request.OrderedTestId);
        if (order is null || result is null || test is null || order.TestConfigurationVersion is null ||
            string.IsNullOrWhiteSpace(result.Barcode) || order.Specimen.Barcode != result.Barcode ||
            string.IsNullOrWhiteSpace(result.InstrumentTestCode) || test.InstrumentTestCode != result.InstrumentTestCode)
            return "Invalid";
        entity.OrderId = revision.OrderId;
        entity.SpecimenId = revision.SpecimenId;
        entity.OrderVersion = revision.Version;
        entity.OrderedTestId = test.Id;
        entity.TestId = test.TestId;
        entity.LisTestId = test.LisTestId;
        entity.ProcessingState = "Matched";
        entity.MatchReason = "ManuallyMatched";
        AddMatchChange(entity);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return "Matched";
    }

    private void AddMatchChange(ReceivedTestResultEntity entity) => db.ResultMatchChanges.Add(new ResultMatchChange
    {
        ResultId = entity.Id, ConsumerInstrumentId = entity.ConsumerInstrumentId, ChangedAt = clock.GetUtcNow(),
        ProcessingState = entity.ProcessingState, MatchReason = entity.MatchReason, OrderId = entity.OrderId,
        SpecimenId = entity.SpecimenId, OrderVersion = entity.OrderVersion, OrderedTestId = entity.OrderedTestId, TestId = entity.TestId, LisTestId = entity.LisTestId
    });

    private async Task MatchResultAsync(ReceivedTestResultEntity entity, ReceivedTestResult result, CancellationToken ct)
    {
        if (result.SchemaVersion != 1) { entity.ProcessingState = "UnsupportedSchema"; entity.MatchReason = "UnsupportedSchema"; return; }
        entity.ProcessingState = "Unmatched";
        if (string.IsNullOrWhiteSpace(result.Barcode)) { entity.MatchReason = "MissingBarcode"; return; }
        if (string.IsNullOrWhiteSpace(result.InstrumentTestCode)) { entity.MatchReason = "MissingInstrumentTestCode"; return; }

        await DatabaseLock.AcquireAsync(db, $"instrument-orders:{result.ConsumerInstrumentId}", ct);
        var source = api?.Value.SourceId;
        var revisions = await db.OrderRevisions.AsNoTracking().Where(x => x.ConsumerInstrumentId == result.ConsumerInstrumentId &&
            x.Barcode == result.Barcode && (source == null || x.SourceId == source)).ToListAsync(ct);
        var orderIds = revisions.Select(x => x.OrderId).Distinct().ToArray();
        var orders = await db.Orders.AsNoTracking().Where(x => orderIds.Contains(x.Id)).ToListAsync(ct);
        var candidates = new List<(StoredOrder Order, OrderRevision Revision, OrderedTestData Test)>();
        var barcodeFound = false;
        var missingHistory = revisions.Any(x => string.IsNullOrEmpty(x.Payload)) ||
            await db.Orders.AsNoTracking().AnyAsync(x => x.ConsumerInstrumentId == result.ConsumerInstrumentId && x.Barcode == result.Barcode &&
                (source == null || x.SourceId == source) && !orderIds.Contains(x.Id), ct);
        foreach (var revision in revisions.Where(x => !x.IsCancelled && !x.IsCompleted && !string.IsNullOrEmpty(x.Payload)))
        {
            var order = JsonSerializer.Deserialize<OrderData>(revision.Payload, JsonDefaults.Options);
            if (order?.Specimen.Barcode != result.Barcode) continue;
            barcodeFound = true;
            if (order.TestConfigurationVersion is null) { missingHistory = true; continue; }
            var owner = orders.Single(x => x.Id == revision.OrderId);
            foreach (var test in order.Tests.Where(x => x.InstrumentTestCode == result.InstrumentTestCode))
                candidates.Add((owner, revision, test));
        }
        if (missingHistory) { entity.MatchReason = "MissingMappingHistory"; return; }
        if (candidates.Count == 0) { entity.MatchReason = barcodeFound ? "TestNotAssigned" : "OrderNotFound"; return; }
        if (candidates.Count > 1) { entity.MatchReason = "AmbiguousAssignment"; return; }
        var match = candidates[0];
        if (match.Order.IsCancelled) { entity.MatchReason = "OrderCancelled"; return; }
        if (match.Order.IsCompleted) { entity.MatchReason = "OrderCompleted"; return; }
        if (match.Order.Version != match.Revision.Version) { entity.MatchReason = "SupersededOrderVersion"; return; }
        entity.OrderId = match.Order.Id;
        entity.SpecimenId = match.Revision.SpecimenId;
        entity.OrderVersion = match.Revision.Version;
        entity.OrderedTestId = match.Test.Id;
        entity.TestId = match.Test.TestId;
        entity.LisTestId = match.Test.LisTestId;
        entity.ProcessingState = "Matched";
        entity.MatchReason = null;
        logger.LogInformation("Result {ResultId} matched to assignment {OrderedTestId} of order {OrderId}", entity.Id, entity.OrderedTestId, entity.OrderId);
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
