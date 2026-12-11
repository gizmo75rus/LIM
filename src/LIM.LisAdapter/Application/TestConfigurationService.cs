using System.Text.Json;
using LIM.LisAdapter.Persistence;
using LIM.SharedKernel.Messages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using LIM.LisAdapter.Messaging;

namespace LIM.LisAdapter.Application;

public sealed class TestConfigurationService(AdapterDbContext db, IOptions<BrokerOptions> broker, TimeProvider clock)
{
    public async Task<Guid> RequestAsync(Guid instrumentId, UpdateInstrumentTestConfiguration? update, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        var request = new InstrumentTestConfigurationRequest(id, instrumentId, update);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        db.TestConfigurationOperations.Add(new TestConfigurationOperation { Id = id, ConsumerInstrumentId = instrumentId });
        db.Outbox.Add(new OutboxMessage
        {
            Id = id, Kind = nameof(InstrumentTestConfigurationRequest), DestinationQueue = broker.Value.TestConfigurationGatewayQueue,
            CreatedAt = clock.GetUtcNow(), Payload = JsonSerializer.Serialize(request, JsonDefaults.Options)
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return id;
    }

    public async Task AcceptAsync(InstrumentTestConfigurationResponse response, CancellationToken ct)
    {
        if (response.Status is not ("Applied" or "Conflict" or "Invalid" or "NotFound") ||
            (response.Status == "Applied") != (response.Configuration is not null))
            throw new InvalidOperationException("Неизвестное состояние ответа менеджера.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await DatabaseLock.AcquireAsync(db, "test-configuration:" + response.ConsumerInstrumentId, ct);
        var operation = await db.TestConfigurationOperations.SingleOrDefaultAsync(x => x.Id == response.RequestId, ct);
        if (operation is null || operation.ConsumerInstrumentId != response.ConsumerInstrumentId)
            throw new InvalidOperationException("Ответ не соответствует запросу конфигурации.");
        var json = JsonSerializer.Serialize(response, JsonDefaults.Options);
        if (operation.Status != "Pending")
        {
            if (operation.Response != json) throw new InvalidOperationException("Повторный ответ содержит другие данные.");
            return;
        }
        if (response.Configuration is { } config)
        {
            if (response.Status != "Applied" || config.ConsumerInstrumentId != operation.ConsumerInstrumentId || config.Version == Guid.Empty ||
                config.Tests is null || config.Tests.Any(x => x.TestId == Guid.Empty || x.IsEnabled && string.IsNullOrWhiteSpace(x.InstrumentTestCode)))
                throw new InvalidOperationException("Менеджер вернул некорректную конфигурацию.");
            var stored = await db.TestConfigurations.FindAsync([config.ConsumerInstrumentId], ct);
            if (stored is null)
            {
                stored = new StoredTestConfiguration { ConsumerInstrumentId = config.ConsumerInstrumentId };
                db.TestConfigurations.Add(stored);
            }
            if (operation.Sequence > stored.RequestSequence)
            {
                stored.RequestSequence = operation.Sequence;
                stored.Payload = JsonSerializer.Serialize(config, JsonDefaults.Options);
            }
        }
        operation.Status = response.Status;
        operation.Response = json;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
