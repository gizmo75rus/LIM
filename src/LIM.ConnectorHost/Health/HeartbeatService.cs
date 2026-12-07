using LIM.ConnectorHost.Connectors;
using LIM.ConnectorHost.Messaging;
using LIM.SharedKernel.Enums;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LIM.ConnectorHost.Health;

/// <summary>
/// Периодическая отправка heartbeat хоста в RabbitMQ.
/// Интервал по умолчанию: 15 секунд.
/// </summary>
public class HeartbeatService : BackgroundService
{
    private readonly IConnectorManager _manager;
    private readonly HostStatusPublisher _publisher;
    private readonly ILogger<HeartbeatService> _logger;
    private readonly int _intervalSeconds;

    public HeartbeatService(
        IConnectorManager manager,
        HostStatusPublisher publisher,
        ILogger<HeartbeatService> logger,
        int intervalSeconds = 15)
    {
        _manager = manager;
        _publisher = publisher;
        _logger = logger;
        _intervalSeconds = intervalSeconds;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("HeartbeatService started, interval={Interval}s", _intervalSeconds);

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(_intervalSeconds));

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                var status = _manager.GetHostStatus();
                var instances = _manager.GetInstances();
                var runningCount = instances.Values.Count(i => i.State == ConnectorState.Running);

                await _publisher.PublishHeartbeatAsync(status.HostId, instances.Count, runningCount);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error sending heartbeat");
            }
        }

        _logger.LogInformation("HeartbeatService stopped");
    }
}
