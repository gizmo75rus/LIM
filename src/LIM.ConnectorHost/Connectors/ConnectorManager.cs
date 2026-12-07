using LIM.Connector.Abstraction;
using LIM.ConnectorHost.Configuration;
using LIM.ConnectorHost.Data;
using LIM.ConnectorHost.Persistence;
using LIM.SharedKernel.Contracts;
using LIM.SharedKernel.Enums;
using LIM.SharedKernel.Messages;
using LIM.SharedKernel.Serialization;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LIM.ConnectorHost.Connectors;

public sealed class ConnectorManager : IConnectorManager, IHostedService
{
    private readonly Dictionary<Guid, ConnectorInstance> _instances = new();
    private readonly Dictionary<Guid, (int Count, DateTimeOffset Due)> _retries = new();
    private readonly object _view = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly IInstrumentDataService _data;
    private readonly AssignmentStore _assignments;
    private readonly InstrumentJournal _journal;
    private readonly LocalConfigStore _configs;
    private readonly ConnectorHostOptions _options;
    private readonly ILoggerFactory _logs;
    private readonly ILogger _logger;
    private readonly DateTimeOffset _started = DateTimeOffset.UtcNow;
    private bool _stopping;

    public ConnectorManager(IInstrumentDataService data, AssignmentStore assignments, InstrumentJournal journal,
        LocalConfigStore configs, ConnectorHostOptions options, ILoggerFactory logs)
    {
        _data = data; _assignments = assignments; _journal = journal; _configs = configs; _options = options;
        _logs = logs; _logger = logs.CreateLogger<ConnectorManager>();
    }

    public async Task StartAsync(CancellationToken ct)
    {
        var config = await _configs.LoadAsync();
        if (string.IsNullOrWhiteSpace(_options.HostId))
            _options.HostId = string.IsNullOrWhiteSpace(config?.HostId) ? Guid.NewGuid().ToString("N") : config.HostId;
        await ApplyConfigurationsAsync(config?.Instruments ?? [], ct);
    }

    public async Task StopAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            _stopping = true;
            await PersistAsync();
            foreach (var instance in GetInstances().Values) await instance.StopAsync(ct);
            await FlushStateEventsAsync(ct);
        }
        finally { _gate.Release(); }
    }

    public async Task ApplyConfigurationsAsync(IReadOnlyList<IConnectorConfiguration> configurations, CancellationToken ct = default)
    {
        if (configurations.GroupBy(c => c.ConsumerInstrumentId).Any(g => g.Count() > 1))
            throw new ArgumentException("Duplicate instrument configuration.");
        foreach (var config in configurations) config.ToConnectorOptions().Validate();
        await _gate.WaitAsync(ct);
        try
        {
            EnsureActive();
            foreach (var instance in GetInstances().Values.Where(i => configurations.All(c => c.ConsumerInstrumentId != i.ConsumerInstrumentId)))
                await RemoveCoreAsync(instance.ConsumerInstrumentId, ct);
            foreach (var configuration in configurations) await ApplyCoreAsync(configuration, false, ct);
            await PersistAsync();
        }
        finally { _gate.Release(); }
    }

    public async Task ApplyConfigurationAsync(IConnectorConfiguration configuration, CancellationToken ct = default)
    {
        configuration.ToConnectorOptions().Validate();
        await _gate.WaitAsync(ct);
        try { EnsureActive(); await ApplyCoreAsync(configuration, false, ct); await PersistAsync(); }
        finally { _gate.Release(); }
    }

    private async Task ApplyCoreAsync(IConnectorConfiguration config, bool force, CancellationToken ct)
    {
        var old = GetInstances().GetValueOrDefault(config.ConsumerInstrumentId);
        var snapshot = ConnectorConfigurationData.From(config);
        if (!force && old?.State == ConnectorState.Running && ConnectorConfigurationData.From(old.Configuration) == snapshot) return;
        if (old != null)
        {
            await old.StopAsync(ct); // Старый экземпляр остаётся под управлением до полного drain.
            old.StateChanged -= RecordState;
        }
        var instance = new ConnectorInstance(snapshot, _data, _logs);
        instance.StateChanged += RecordState;
        lock (_view) _instances[config.ConsumerInstrumentId] = instance;
        await _assignments.RequestAsync(config.ConsumerInstrumentId, _options.RabbitMQConnection.Queue, ct);
        try { await instance.StartAsync(ct); }
        catch (Exception exception) { _logger.LogError(exception, "Start failed for {InstrumentId}; supervision will retry", config.ConsumerInstrumentId); }
    }

    public async Task RemoveInstrumentAsync(Guid id, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { EnsureActive(); await RemoveCoreAsync(id, ct); _retries.Remove(id); await PersistAsync(); }
        finally { _gate.Release(); }
    }
    private async Task RemoveCoreAsync(Guid id, CancellationToken ct)
    {
        if (!GetInstances().TryGetValue(id, out var instance)) return;
        await instance.StopAsync(ct);
        instance.StateChanged -= RecordState;
        lock (_view) _instances.Remove(id);
    }

    public async Task RestartInstrumentAsync(Guid id, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            EnsureActive();
            if (!GetInstances().TryGetValue(id, out var instance)) throw new KeyNotFoundException("Instrument is not assigned to this host.");
            await ApplyCoreAsync(instance.Configuration, true, ct);
            await PersistAsync();
        }
        finally { _gate.Release(); }
    }

    public async Task SuperviseAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (_stopping) return;
            foreach (var instance in GetInstances().Values)
            {
                var now = DateTimeOffset.UtcNow;
                await _assignments.RequestAsync(instance.ConsumerInstrumentId, _options.RabbitMQConnection.Queue, ct);
                if (instance.State == ConnectorState.Running && now - instance.StartedAt > TimeSpan.FromMinutes(1)) _retries.Remove(instance.ConsumerInstrumentId);
                if (instance.State != ConnectorState.Failed) continue;
                var retry = _retries.GetValueOrDefault(instance.ConsumerInstrumentId);
                if (retry.Due == default)
                {
                    _retries[instance.ConsumerInstrumentId] = (1, now.AddSeconds(1));
                    continue;
                }
                if (now < retry.Due) continue;
                var count = Math.Min(retry.Count + 1, 6);
                _retries[instance.ConsumerInstrumentId] = (count, now.AddSeconds(Math.Min(30, Math.Pow(2, count - 1))));
                await ApplyCoreAsync(instance.Configuration, true, ct);
            }
        }
        finally { _gate.Release(); }
    }

    private void RecordState(ConnectorInstance instance, ConnectorState previous, ConnectorState current)
    {
        // Публикацию выполняет отдельный сервис из долговечного журнала.
        _stateNotifications.Writer.TryWrite(new InstrumentStateChanged
        {
            HostId = _options.HostId, ConsumerInstrumentId = instance.ConsumerInstrumentId,
            PreviousState = previous, NewState = current, Error = instance.LastError?.Message, ChangedAt = DateTimeOffset.UtcNow
        });
    }
    private readonly System.Threading.Channels.Channel<InstrumentStateChanged> _stateNotifications = System.Threading.Channels.Channel.CreateUnbounded<InstrumentStateChanged>();
    public async Task FlushStateEventsAsync(CancellationToken ct)
    {
        while (_stateNotifications.Reader.TryRead(out var state))
        {
            var id = InstrumentIdentity.Create(state.HostId, state.ConsumerInstrumentId.ToString(), state.ChangedAt.ToString("O"), state.NewState.ToString());
            try { await _journal.AppendAsync(nameof(InstrumentStateChanged), id, state, ct: ct); }
            catch { _stateNotifications.Writer.TryWrite(state); throw; }
        }
    }
    private void EnsureActive() { if (_stopping) throw new InvalidOperationException("ConnectorHost is stopping."); }
    private Task PersistAsync() => _configs.SaveAsync(_options.HostId, GetInstances().Values.Select(i => i.Configuration));
    public IReadOnlyDictionary<Guid, ConnectorInstance> GetInstances() { lock (_view) return new Dictionary<Guid, ConnectorInstance>(_instances); }
    public IHostStatus GetHostStatus() => new HostStatusData
    {
        HostId = _options.HostId, ConnectedAt = _started,
        Instruments = GetInstances().Values.Select(instance => new InstrumentStatusData
        {
            ConsumerInstrumentId = instance.ConsumerInstrumentId, State = instance.State,
            LastError = instance.LastError?.Message, LastHeartbeat = instance.LastActivityAt
        }).ToArray()
    };
}
