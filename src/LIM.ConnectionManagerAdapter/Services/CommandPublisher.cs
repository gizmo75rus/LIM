using LIM.SharedKernel.Messages;
using LIM.SharedKernel.Enums;
using LIM.ConnectionManagerAdapter.Models;
using Microsoft.Extensions.Logging;
using Rebus.Bus;

namespace LIM.ConnectionManagerAdapter.Services;

/// <summary>
/// Преобразует HTTP-запросы в Rebus-команды и публикует в RabbitMQ.
/// </summary>
public class CommandPublisher
{
    private readonly IBus _bus;
    private readonly ILogger<CommandPublisher> _logger;

    public CommandPublisher(IBus bus, ILogger<CommandPublisher> logger)
    {
        _bus = bus;
        _logger = logger;
    }

    /// <summary>
    /// Публикует команду ApplyConnectorConfiguration.
    /// </summary>
    public async Task PublishApplyConfigurationAsync(
        InstrumentConfigurationDto instrument,
        string idempotencyKey,
        CancellationToken ct = default)
    {
        if (!Enum.TryParse(instrument.Profile, ignoreCase: true, out InstrumentProfile profile))
        {
            throw new ArgumentException(
                $"Invalid instrument profile: '{instrument.Profile}'. " +
                $"Supported values: {string.Join(", ", Enum.GetNames<InstrumentProfile>())}",
                nameof(instrument.Profile));
        }

        if (!Enum.TryParse(instrument.TransportMode, ignoreCase: true, out TransportMode transportMode))
        {
            throw new ArgumentException(
                $"Invalid transport mode: '{instrument.TransportMode}'. " +
                $"Supported values: {string.Join(", ", Enum.GetNames<TransportMode>())}",
                nameof(instrument.TransportMode));
        }

        if (!TimeSpan.TryParse(instrument.ExportInterval, out var exportInterval))
        {
            throw new ArgumentException(
                $"Invalid export interval: '{instrument.ExportInterval}'. Use TimeSpan format (e.g. '00:00:30').",
                nameof(instrument.ExportInterval));
        }

        if (instrument.Port <= 0 || instrument.Port > 65535)
        {
            throw new ArgumentException(
                $"Invalid port number: {instrument.Port}. Must be between 1 and 65535.",
                nameof(instrument.Port));
        }

        var command = new ApplyConnectorConfiguration
        {
            TargetHostId = "*",
            Configuration = new ConnectorConfigurationData
            {
                ConsumerInstrumentId = instrument.ConsumerInstrumentId,
                Profile = profile,
                SystemName = instrument.SystemName,
                AnalyzerName = instrument.AnalyzerName,
                TransportMode = transportMode,
                HostAddress = instrument.HostAddress,
                Port = instrument.Port,
                ExportInterval = exportInterval
            },
            IdempotencyKey = idempotencyKey,
            SentAt = DateTimeOffset.UtcNow
        };

        await _bus.Send(command);
        _logger.LogInformation("Published ApplyConnectorConfiguration for {InstrumentId}, key={Key}",
            instrument.ConsumerInstrumentId, idempotencyKey);
    }

    /// <summary>
    /// Публикует команду RemoveInstrument.
    /// </summary>
    public async Task PublishRemoveInstrumentAsync(
        Guid consumerInstrumentId,
        string idempotencyKey,
        CancellationToken ct = default)
    {
        var command = new RemoveInstrument
        {
            TargetHostId = "*",
            ConsumerInstrumentId = consumerInstrumentId,
            IdempotencyKey = idempotencyKey,
            SentAt = DateTimeOffset.UtcNow
        };

        await _bus.Send(command);
        _logger.LogInformation("Published RemoveInstrument for {InstrumentId}, key={Key}",
            consumerInstrumentId, idempotencyKey);
    }

    /// <summary>
    /// Публикует команду RestartInstrument.
    /// </summary>
    public async Task PublishRestartInstrumentAsync(
        Guid consumerInstrumentId,
        string idempotencyKey,
        CancellationToken ct = default)
    {
        var command = new RestartInstrument
        {
            TargetHostId = "*",
            ConsumerInstrumentId = consumerInstrumentId,
            IdempotencyKey = idempotencyKey,
            SentAt = DateTimeOffset.UtcNow
        };

        await _bus.Send(command);
        _logger.LogInformation("Published RestartInstrument for {InstrumentId}, key={Key}",
            consumerInstrumentId, idempotencyKey);
    }
}
