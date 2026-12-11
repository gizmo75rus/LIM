using System.Text.Json;
using LIM.LisAdapter.Application;
using LIM.LisAdapter.Persistence;
using LIM.SharedKernel.Messages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Rebus.Messages;

namespace LIM.LisAdapter.Messaging;

public sealed class OutboxSender(IServiceScopeFactory scopes, AdapterBus bus, IOptions<BrokerOptions> options,
    TimeProvider clock, ILogger<OutboxSender> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await SendNextAsync(stoppingToken)) continue;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception) { logger.LogError(exception, "Не удалось отправить Outbox; запись сохранена для повтора"); }
            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
        }
    }

    public async Task<bool> SendNextAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdapterDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Один отправитель среди всех экземпляров; порядок версий не меняется при конкуренции.
        await DatabaseLock.AcquireAsync(db, "outbox-sender", ct);
        var entry = await db.Outbox.Where(x => x.SentAt == null).OrderBy(x => x.Sequence)
            .FirstOrDefaultAsync(ct);
        if (entry is null) return false;
        try
        {
            object message = entry.Kind switch
            {
                nameof(OrderChanged) => JsonSerializer.Deserialize<OrderChanged>(entry.Payload, JsonDefaults.Options)!,
                nameof(ExportResultData) => JsonSerializer.Deserialize<ExportResultData>(entry.Payload, JsonDefaults.Options)!,
                nameof(AssignmentSnapshot) => JsonSerializer.Deserialize<AssignmentSnapshot>(entry.Payload, JsonDefaults.Options)!,
                nameof(InstrumentTestConfigurationRequest) => JsonSerializer.Deserialize<InstrumentTestConfigurationRequest>(entry.Payload, JsonDefaults.Options)!,
                _ => throw new InvalidOperationException("Unsupported Outbox message kind.")
            };
            await bus.Delivery.SendAsync(bus.Current, entry.DestinationQueue ?? options.Value.ConnectorHostQueue, message, entry.Id);
            entry.SentAt = clock.GetUtcNow();
            entry.LastError = null;
        }
        catch (Exception exception)
        {
            entry.Attempts++;
            entry.LastError = exception.GetType().Name;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            throw;
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }
}
