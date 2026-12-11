using LIM.LisAdapter.Api;
using LIM.LisAdapter.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LIM.LisAdapter.Application;

/// <summary>Запрашивает подтверждённые настройки менеджера при запуске и периодически.</summary>
public sealed class TestConfigurationRefreshService(IServiceScopeFactory scopes, IOptions<AdapterApiOptions> options,
    ILogger<TestConfigurationRefreshService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AdapterDbContext>();
                var service = scope.ServiceProvider.GetRequiredService<TestConfigurationService>();
                var retryBefore = DateTimeOffset.UtcNow.AddSeconds(-30);
                var pendingIds = db.TestConfigurationOperations.Where(x => x.Status == "Pending").Select(x => x.Id);
                await db.Outbox.Where(x => pendingIds.Contains(x.Id) && x.SentAt != null && x.SentAt < retryBefore)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.SentAt, (DateTimeOffset?)null), ct);
                foreach (var instrumentId in options.Value.AllowedInstrumentIds)
                {
                    if (!await db.TestConfigurationOperations.AnyAsync(x => x.ConsumerInstrumentId == instrumentId && x.Status == "Pending", ct))
                        await service.RequestAsync(instrumentId, null, ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogError(ex, "Не удалось запросить конфигурации тестов"); }
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
        }
    }
}
