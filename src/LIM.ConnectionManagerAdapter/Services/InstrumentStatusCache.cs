using LIM.SharedKernel.Contracts;
using LIM.SharedKernel.Messages;
using LIM.ConnectionManagerAdapter.Models;
using Microsoft.Extensions.Logging;
using Rebus.Handlers;

namespace LIM.ConnectionManagerAdapter.Services;

/// <summary>
/// Rebus-обработчик сообщений HostStatusReport.
/// Обновляет кэш статусов коннекторов при получении отчётов от ConnectorHost.
/// </summary>
public class HostStatusReportHandler : IHandleMessages<HostStatusReport>
{
    private readonly InstrumentStatusCache _statusCache;
    private readonly ILogger<HostStatusReportHandler> _logger;

    public HostStatusReportHandler(
        InstrumentStatusCache statusCache,
        ILogger<HostStatusReportHandler> logger)
    {
        _statusCache = statusCache;
        _logger = logger;
    }

    /// <summary>
    /// Обрабатывает отчёт о статусе хоста и обновляет кэш.
    /// </summary>
    public async Task Handle(HostStatusReport report)
    {
        _statusCache.Update(report);

        _logger.LogDebug("Updated status cache from report for {HostId}: {Count} instruments",
            report.HostId, report.Instruments.Count);
    }
}

/// <summary>
/// Кэширует статусы коннекторов из сообщений HostStatusReport.
/// Используется ConnectorsController для быстрого ответа без запроса к ConnectorHost.
/// </summary>
public class InstrumentStatusCache
{
    private readonly Dictionary<Guid, ConnectorStatusDto> _cache = new();
    private readonly object _lock = new();
    private readonly ILogger<InstrumentStatusCache> _logger;

    public InstrumentStatusCache(ILogger<InstrumentStatusCache> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Обновляет кэш данными из отчёта о статусе хоста.
    /// </summary>
    public void Update(HostStatusReport report)
    {
        lock (_lock)
        {
            foreach (var instrument in report.Instruments)
            {
                _cache[instrument.ConsumerInstrumentId] = new ConnectorStatusDto
                {
                    ConsumerInstrumentId = instrument.ConsumerInstrumentId,
                    State = instrument.State.ToString(),
                    LastError = instrument.LastError,
                    LastHeartbeat = instrument.LastHeartbeat?.ToString("o")
                };
            }
        }

        _logger.LogDebug("Updated status cache from report for {HostId}: {Count} instruments",
            report.HostId, report.Instruments.Count);
    }

    /// <summary>
    /// Возвращает все кэшированные статусы.
    /// </summary>
    public IReadOnlyList<ConnectorStatusDto> GetAll()
    {
        lock (_lock)
            return _cache.Values.ToList().AsReadOnly();
    }

    /// <summary>
    /// Возвращает статус конкретного коннектора.
    /// </summary>
    public ConnectorStatusDto? Get(Guid consumerInstrumentId)
    {
        lock (_lock)
            return _cache.TryGetValue(consumerInstrumentId, out var status) ? status : null;
    }
}
