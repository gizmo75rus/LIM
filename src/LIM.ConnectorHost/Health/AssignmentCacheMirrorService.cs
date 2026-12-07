using LIM.ConnectorHost.Data;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LIM.ConnectorHost.Health;

public sealed class AssignmentCacheMirrorService(AssignmentStore assignments, Lazy<Task<StackExchange.Redis.IConnectionMultiplexer>> connection,
    ILogger<AssignmentCacheMirrorService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await assignments.MirrorNextAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Redis mirror unavailable; local durable assignments remain usable");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    public override void Dispose()
    {
        base.Dispose();
        if (!connection.IsValueCreated) return;
        // Не блокируем остановку на первоначальном сетевом подключении.
        _ = connection.Value.ContinueWith(task =>
        {
            if (task.IsCompletedSuccessfully) task.Result.Dispose();
            else if (task.IsFaulted) _ = task.Exception;
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }
}
