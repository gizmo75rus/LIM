using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LIM.LisAdapter.Persistence;
using LIM.SharedKernel.Messages;
using Microsoft.EntityFrameworkCore;

namespace LIM.LisAdapter.Application;

public sealed class ReceptionService(AdapterDbContext db, TimeProvider clock)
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
                throw new InvalidOperationException("Идентификатор сообщения повторно использован с другими данными; оригинал сохранён в incoming_messages.");
            await transaction.CommitAsync(ct);
            return;
        }

        var now = clock.GetUtcNow();
        switch (message)
        {
            case ReceivedTestResult result:
                db.TestResults.Add(new ReceivedTestResultEntity
                {
                    Id = id, ConsumerInstrumentId = result.ConsumerInstrumentId, Payload = payload,
                    StoredAt = now, TransportKey = transportKey,
                    ProcessingState = result.SchemaVersion == 1 ? "Pending" : "UnsupportedSchema"
                });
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
                    SequenceNumber = raw.SequenceNumber, CapturedAt = raw.CapturedAt.ToUniversalTime(),
                    Direction = (int)raw.Direction, Payload = raw.Payload ?? Array.Empty<byte>(), TransportKey = transportKey
                });
                break;
        }
        db.Inbox.Add(new InboxMessage { Key = key, Fingerprint = hash, StoredAt = now });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
