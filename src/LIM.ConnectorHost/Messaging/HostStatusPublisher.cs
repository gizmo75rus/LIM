using LIM.SharedKernel.Contracts;
using LIM.SharedKernel.Messages;
using LIM.ConnectorHost.Connectors;
using Microsoft.Extensions.Logging;
using Rebus.Bus;

namespace LIM.ConnectorHost.Messaging;

/// <summary>
/// Публикатор статусов хоста и приборов в RabbitMQ.
/// Используется ConnectorManager и сервисами здоровья для отправки отчётов.
/// </summary>
public class HostStatusPublisher
{
    private readonly IBus _bus;
    private readonly ILogger<HostStatusPublisher> _logger;

    public HostStatusPublisher(IBus bus, ILogger<HostStatusPublisher> logger)
    {
        _bus = bus;
        _logger = logger;
    }

    /// <summary>
    /// Публикует heartbeat хоста.
    /// </summary>
    public async Task PublishHeartbeatAsync(string hostId, int totalInstruments, int runningInstruments)
    {
        var heartbeat = new HostHeartbeat
        {
            HostId = hostId,
            SentAt = DateTimeOffset.UtcNow,
            TotalInstruments = totalInstruments,
            RunningInstruments = runningInstruments
        };

        try
        {
            await _bus.Publish(heartbeat);
            _logger.LogDebug("Published heartbeat for {HostId}: {Running}/{Total}",
                hostId, runningInstruments, totalInstruments);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to publish heartbeat for {HostId}", hostId);
        }
    }

    /// <summary>
    /// Публикует отчёт о состоянии хоста.
    /// </summary>
    public async Task PublishStatusReportAsync(IHostStatus status)
    {
        var report = new HostStatusReport
        {
            HostId = status.HostId,
            SentAt = DateTimeOffset.UtcNow,
            Instruments = status.Instruments
        };

        try
        {
            await _bus.Publish(report);
            _logger.LogDebug("Published status report for {HostId}: {InstrumentCount} instruments",
                status.HostId, status.Instruments.Count);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to publish status report for {HostId}", status.HostId);
        }
    }

    /// <summary>
    /// Публикует событие изменения состояния прибора.
    /// </summary>
    public async Task PublishStateChangedAsync(string hostId, Guid consumerInstrumentId,
        LIM.SharedKernel.Enums.ConnectorState newState, LIM.SharedKernel.Enums.ConnectorState previousState, string? error)
    {
        var stateChanged = new InstrumentStateChanged
        {
            HostId = hostId,
            ConsumerInstrumentId = consumerInstrumentId,
            NewState = newState,
            PreviousState = previousState,
            Error = error,
            ChangedAt = DateTimeOffset.UtcNow
        };

        try
        {
            await _bus.Publish(stateChanged);
            _logger.LogDebug("Published state change for {InstrumentId}: {PreviousState} -> {NewState}",
                consumerInstrumentId, previousState, newState);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to publish state change for {InstrumentId}", consumerInstrumentId);
        }
    }
}
