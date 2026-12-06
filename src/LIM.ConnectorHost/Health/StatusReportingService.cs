using LIM.ConnectorHost.Connectors;
using LIM.ConnectorHost.Messaging;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LIM.ConnectorHost.Health;

/// <summary>
/// Периодическая отправка отчёта о состоянии хоста и приборов в RabbitMQ.
/// Интервал по умолчанию: 30 секунд.
/// </summary>
public class StatusReportingService : BackgroundService
{
    private readonly IConnectorManager _manager;
    private readonly HostStatusPublisher _publisher;
    private readonly ILogger<StatusReportingService> _logger;
    private readonly int _intervalSeconds;

    public StatusReportingService(
        IConnectorManager manager,
        HostStatusPublisher publisher,
        ILogger<StatusReportingService> logger,
        int intervalSeconds = 30)
    {
        _manager = manager;
        _publisher = publisher;
        _logger = logger;
        _intervalSeconds = intervalSeconds;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("StatusReportingService started, interval={Interval}s", _intervalSeconds);

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(_intervalSeconds));

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                var status = _manager.GetHostStatus();
                await _publisher.PublishStatusReportAsync(status);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error sending status report");
            }
        }

        _logger.LogInformation("StatusReportingService stopped");
    }
}
