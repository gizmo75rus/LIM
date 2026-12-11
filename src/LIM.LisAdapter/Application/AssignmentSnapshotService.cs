using System.Data;
using System.Text.Json;
using LIM.LisAdapter.Api;
using LIM.LisAdapter.Messaging;
using LIM.LisAdapter.Persistence;
using LIM.SharedKernel.Messages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Rebus.Bus;

namespace LIM.LisAdapter.Application;

public sealed class AssignmentSnapshotService(AdapterDbContext db, IOptions<AdapterApiOptions> api, IOptions<BrokerOptions> broker)
{
    public async Task ReplyAsync(AssignmentSnapshotRequested request, CancellationToken ct)
    {
        if (request.SchemaVersion != 1 || request.SourceId != api.Value.SourceId || request.Id == Guid.Empty || !api.Value.AllowedInstrumentIds.Contains(request.ConsumerInstrumentId) ||
            request.ReplyQueue != broker.Value.ConnectorHostQueue)
            throw new InvalidOperationException("Assignment snapshot request is outside the configured scope.");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await DatabaseLock.AcquireAsync(db, "assignment-snapshot:" + request.Id, ct);
        var previous = await db.Outbox.FindAsync(new object[] { request.Id }, ct);
        if (previous != null)
        {
            if (previous.Kind != nameof(AssignmentSnapshot) || previous.DestinationQueue != request.ReplyQueue)
                throw new InvalidOperationException("Snapshot request identity reused.");
            var previousSnapshot = JsonSerializer.Deserialize<AssignmentSnapshot>(previous.Payload, JsonDefaults.Options)!;
            if (previousSnapshot.ConsumerInstrumentId != request.ConsumerInstrumentId)
                throw new InvalidOperationException("Snapshot request instrument changed.");
            previous.SentAt = null;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return;
        }
        var stored = await db.Orders.AsNoTracking().Where(order => order.SourceId == api.Value.SourceId &&
            order.ConsumerInstrumentId == request.ConsumerInstrumentId).ToListAsync(ct);
        var orders = stored.Select(order => new OrderChanged
        {
            Id = order.Id, SourceId = order.SourceId, Version = order.Version, IsCancelled = order.IsCancelled, IsCompleted = order.IsCompleted,
            Order = JsonSerializer.Deserialize<OrderData>(order.Payload, JsonDefaults.Options)!
        }).Where(order => order.Order.ConsumerInstrumentId == request.ConsumerInstrumentId).ToArray();
        var storedConfiguration = await db.TestConfigurations.AsNoTracking()
            .SingleOrDefaultAsync(x => x.ConsumerInstrumentId == request.ConsumerInstrumentId, ct)
            ?? throw new InvalidOperationException("Конфигурация тестов ещё не получена от менеджера.");
        var testConfiguration = JsonSerializer.Deserialize<InstrumentTestConfiguration>(storedConfiguration.Payload, JsonDefaults.Options)
            ?? throw new InvalidOperationException("Некорректная локальная конфигурация тестов.");
        var snapshot = new AssignmentSnapshot
        {
            SourceId = api.Value.SourceId, RequestId = request.Id, ConsumerInstrumentId = request.ConsumerInstrumentId, Orders = orders,
            TestMappings = testConfiguration.Tests.Where(r => r.IsEnabled)
                .Select(r => new InstrumentTestMappingData
                {
                    ConsumerInstrumentId = request.ConsumerInstrumentId,
                    TestId = r.TestId,
                    InstrumentTestCode = r.InstrumentTestCode ?? string.Empty,
                    InstrumentAssayNumber = r.InstrumentAssayNumber?.ToString()
                })
                .ToList()
        };
        db.Outbox.Add(new OutboxMessage
        {
            Id = request.Id, Kind = nameof(AssignmentSnapshot), DestinationQueue = request.ReplyQueue,
            CreatedAt = DateTimeOffset.UtcNow, Payload = JsonSerializer.Serialize(snapshot, JsonDefaults.Options)
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}
