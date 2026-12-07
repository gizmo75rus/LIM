using LIM.ConnectorHost.Connectors;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LIM.ConnectorHost.Health;

public sealed class ConnectorSupervisionService(ConnectorManager manager, ILogger<ConnectorSupervisionService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await manager.SuperviseAsync(stoppingToken); await manager.FlushStateEventsAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception exception) { logger.LogError(exception, "Connector supervision failed; retry on next cycle"); }
        }
    }
}
