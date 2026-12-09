using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LIM.LisAdapter.Persistence;
using LIM.SharedKernel.Messages;
using Microsoft.EntityFrameworkCore;

namespace LIM.LisAdapter.Application;

public sealed record SubmitOrderRequest(int Version, bool IsCancelled, OrderData Order);
public sealed record OrderReceipt(Guid OrderId, int Version, Guid EventId, bool IsReplay);
public sealed class OrderConflictException(string message) : Exception(message);

public sealed class OrderService(AdapterDbContext db, TimeProvider clock)
{
    public async Task<OrderReceipt> SubmitAsync(string sourceId, SubmitOrderRequest request, CancellationToken ct)
    {
        var errors = OrderValidation.Validate(request);
        if (errors.Count != 0) throw new ArgumentException(string.Join(" ", errors));
        var json = JsonSerializer.Serialize(request, JsonDefaults.Options);
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await DatabaseLock.AcquireAsync(db, $"order:{request.Order.Id}", ct);
        var stored = await db.Orders.SingleOrDefaultAsync(x => x.Id == request.Order.Id, ct);
        if (stored is not null && stored.SourceId != sourceId)
            throw new OrderConflictException("Задание принадлежит другому источнику.");
        if (stored is not null && JsonSerializer.Deserialize<OrderData>(stored.Payload, JsonDefaults.Options)!
                .ConsumerInstrumentId != request.Order.ConsumerInstrumentId)
            throw new OrderConflictException("Прибор существующего задания изменить нельзя; отмените задание и создайте новое.");

        var previous = await db.OrderRevisions.FindAsync(new object[] { request.Order.Id, request.Version }, ct);
        if (previous is not null)
        {
            if (previous.Fingerprint != fingerprint)
                throw new OrderConflictException("Эта версия уже принята с другими данными.");
            await transaction.CommitAsync(ct);
            return new(request.Order.Id, request.Version, previous.EventId, true);
        }

        if (request.Version != (stored?.Version ?? 0) + 1)
            throw new OrderConflictException("Ожидается следующая последовательная версия задания, начиная с 1.");

        var changed = new OrderChanged
        {
            Id = Guid.NewGuid(), SourceId = sourceId, Version = request.Version,
            IsCancelled = request.IsCancelled, ChangedAt = clock.GetUtcNow(), Order = request.Order
        };
        if (stored is null)
        {
            stored = new StoredOrder { Id = request.Order.Id, SourceId = sourceId };
            db.Orders.Add(stored);
        }
        stored.Version = request.Version;
        stored.ConsumerInstrumentId = request.Order.ConsumerInstrumentId;
        stored.IsCancelled = request.IsCancelled;
        stored.Barcode = request.Order.Specimen.Barcode;
        stored.Payload = JsonSerializer.Serialize(request.Order, JsonDefaults.Options);
        db.OrderRevisions.Add(new OrderRevision
        {
            OrderId = stored.Id, Version = request.Version, Fingerprint = fingerprint, EventId = changed.Id
        });
        db.Outbox.Add(new OutboxMessage
        {
            Id = changed.Id, CreatedAt = changed.ChangedAt,
            Payload = JsonSerializer.Serialize(changed, JsonDefaults.Options)
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new(stored.Id, stored.Version, changed.Id, false);
    }
}

public static class JsonDefaults
{
    public static JsonSerializerOptions Options => SharedKernel.Serialization.LimJson.Options;
}
