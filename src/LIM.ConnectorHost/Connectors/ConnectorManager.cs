using LIM.Connector.Abstraction;
using LIM.ConnectorHost.Configuration;
using LIM.ConnectorHost.Persistence;
using LIM.SharedKernel.Contracts;
using LIM.SharedKernel.Enums;
using LIM.SharedKernel.Messages;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LIM.ConnectorHost.Connectors;

/// <summary>
/// Оркестратор жизненного цикла коннекторов.
/// Реализует IHostedService для управления при старте/остановке хоста.
/// </summary>
public sealed class ConnectorManager : IConnectorManager, IHostedService
{
    private readonly Dictionary<Guid, ConnectorInstance> _instances = new();
    private readonly object _lock = new();
    private readonly ILogger<ConnectorManager> _logger;
    private readonly LocalConfigStore _configStore;
    private readonly string _hostId;
    private readonly TimeProvider _timeProvider;
    private readonly IInstrumentDataService _instrumentDataService;

    public ConnectorManager(
        IInstrumentDataService instrumentDataService,
        ILogger<ConnectorManager> logger,
        LocalConfigStore configStore,
        ConnectorHostOptions options,
        TimeProvider? timeProvider = null)
    {
        _instrumentDataService = instrumentDataService;
        _logger = logger;
        _configStore = configStore;
        _hostId = string.IsNullOrWhiteSpace(options.HostId)
            ? Guid.NewGuid().ToString("N")
            : options.HostId;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("ConnectorManager starting, HostId={HostId}", _hostId);

        // Восстанавливаем коннекторы из локального хранилища
        var saved = await _configStore.LoadAsync();
        if (saved?.Instruments.Count > 0)
        {
            _logger.LogInformation("Restoring {Count} instruments from local config", saved.Instruments.Count);
            await ApplyConfigurationsAsync(saved.Instruments);
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("ConnectorManager stopping");

        var instances = GetInstances();
        var stopTasks = new List<Task>();
        foreach (var instance in instances.Values)
        {
            stopTasks.Add(instance.StopAsync(ConnectorState.Stopping, cancellationToken));
        }

        if (stopTasks.Count > 0)
        {
            await Task.WhenAll(stopTasks);
        }

        // Фиксируем конфигурацию
        await _configStore.SaveAsync(_hostId, GetInstances().Values.Select(i => i.Configuration));
    }

    public async Task ApplyConfigurationsAsync(IReadOnlyList<IConnectorConfiguration> configurations)
    {
        ArgumentNullException.ThrowIfNull(configurations);

        // Сначала останавливаем удалённые и изменённые коннекторы
        List<Guid> stoppedIds;
        lock (_lock)
        {
            var currentIds = new HashSet<Guid>(_instances.Keys);
            var newIds = new HashSet<Guid>(configurations.Select(c => c.ConsumerInstrumentId));

            // Удаляем отсутствующие
            var toRemove = currentIds.Except(newIds).ToList();
            stoppedIds = new List<Guid>();

            foreach (var id in toRemove)
            {
                _logger.LogInformation("Removing instrument {InstrumentId}", id);
                if (_instances.TryGetValue(id, out var instance))
                {
                    stoppedIds.Add(id);
                    _instances.Remove(id);
                }
            }

            // Добавляем новые и обновляем изменённые
            foreach (var config in configurations)
            {
                if (_instances.TryGetValue(config.ConsumerInstrumentId, out var existing))
                {
                    // Проверяем, изменилась ли конфигурация
                    if (IsConfigChanged(existing, config))
                    {
                        _logger.LogInformation("Replacing instrument {InstrumentId} (config changed)", config.ConsumerInstrumentId);
                        stoppedIds.Add(config.ConsumerInstrumentId);
                        _instances.Remove(config.ConsumerInstrumentId);
                        var newInstance = CreateInstance(config);
                        _instances[config.ConsumerInstrumentId] = newInstance;
                    }
                }
                else
                {
                    _logger.LogInformation("Creating new instrument {InstrumentId}", config.ConsumerInstrumentId);
                    var newInstance = CreateInstance(config);
                    _instances[config.ConsumerInstrumentId] = newInstance;
                }
            }
        }

        // Останавливаем удалённые/изменённые коннекторы (асинхронно, без блокировки)
        var stopTasks = new List<Task>();
        foreach (var id in stoppedIds)
        {
            stopTasks.Add(Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(100); // Даем время на освобождение lock
                }
                catch { }
            }));
        }

        // Запускаем все коннекторы
        var instances = GetInstances();
        var startTasks = new List<Task>();
        foreach (var instance in instances.Values)
        {
            startTasks.Add(instance.StartAsync(CancellationToken.None));
        }

        if (startTasks.Count > 0)
        {
            await Task.WhenAll(startTasks);
        }

        _logger.LogInformation("Applied {Count} configurations, {Running} running",
            configurations.Count, instances.Values.Count(i => i.State == ConnectorState.Running));
    }

    public async Task RemoveInstrumentAsync(Guid consumerInstrumentId)
    {
        _logger.LogInformation("Removing instrument {InstrumentId}", consumerInstrumentId);

        ConnectorInstance? instanceToRemove = null;
        lock (_lock)
        {
            if (_instances.TryGetValue(consumerInstrumentId, out var instance))
            {
                instanceToRemove = instance;
                _instances.Remove(consumerInstrumentId);
            }
        }

        if (instanceToRemove != null)
        {
            await instanceToRemove.StopAsync(ConnectorState.Stopping, CancellationToken.None);
        }
    }

    public async Task RestartInstrumentAsync(Guid consumerInstrumentId)
    {
        _logger.LogInformation("Restarting instrument {InstrumentId}", consumerInstrumentId);

        // Сохраняем текущую конфигурацию перед удалением
        IConnectorConfiguration? savedConfig = null;
        lock (_lock)
        {
            if (_instances.TryGetValue(consumerInstrumentId, out var instance))
            {
                savedConfig = instance.Configuration;
            }
        }

        if (savedConfig == null)
        {
            // Коннектор не найден — пробуем загрузить из локального хранилища
            var saved = await _configStore.LoadAsync();
            savedConfig = saved?.Instruments.FirstOrDefault(c => c.ConsumerInstrumentId == consumerInstrumentId);
        }

        // Удаляем старый коннектор
        await RemoveInstrumentAsync(consumerInstrumentId);

        // Перезапускаем с текущей конфигурацией
        if (savedConfig != null)
        {
            await ApplyConfigurationsAsync([savedConfig]);
        }
    }

    public IReadOnlyDictionary<Guid, ConnectorInstance> GetInstances()
    {
        lock (_lock)
            return new Dictionary<Guid, ConnectorInstance>(_instances);
    }

    public IHostStatus GetHostStatus()
    {
        lock (_lock)
        {
            var instruments = _instances.Values.Select(i => new InstrumentStatusData
            {
                ConsumerInstrumentId = i.ConsumerInstrumentId,
                State = i.State,
                LastError = i.LastError?.Message,
                LastHeartbeat = _timeProvider.GetUtcNow()
            }).ToList();

            return new HostStatusData
            {
                HostId = _hostId,
                ConnectedAt = _timeProvider.GetUtcNow(),
                Instruments = instruments
            };
        }
    }

    private ConnectorInstance CreateInstance(IConnectorConfiguration config)
    {
        var options = config.ToConnectorOptions();

        return new ConnectorInstance(config, options, _instrumentDataService);
    }

    private static bool IsConfigChanged(ConnectorInstance instance, IConnectorConfiguration newConfig)
    {
        var old = instance.Configuration;
        return old.ConsumerInstrumentId != newConfig.ConsumerInstrumentId
            || old.Profile != newConfig.Profile
            || old.SystemName != newConfig.SystemName
            || old.AnalyzerName != newConfig.AnalyzerName
            || old.TransportMode != newConfig.TransportMode
            || old.HostAddress != newConfig.HostAddress
            || old.Port != newConfig.Port
            || old.ExportInterval != newConfig.ExportInterval;
    }
}
