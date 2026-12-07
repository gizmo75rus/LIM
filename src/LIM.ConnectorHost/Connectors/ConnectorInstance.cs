using LIM.Connector.Abstraction;
using LIM.ConnectorHost.Configuration;
using LIM.SharedKernel.Contracts;
using LIM.SharedKernel.Enums;
using Microsoft.Extensions.Logging;
using LIM.Connector.Events;

namespace LIM.ConnectorHost.Connectors;

public sealed class ConnectorInstance : IAsyncDisposable
{
    private readonly IInstrumentDataService _data;
    private readonly ILoggerFactory _logs;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private LIM.Connector.Connector? _connector;
    private Task? _run;
    private Task? _observer;
    private Task? _disposal;
    private volatile ConnectorState _state = ConnectorState.Created;
    private long _lastActivityTicks;
    public Guid ConsumerInstrumentId => Configuration.ConsumerInstrumentId;
    public IConnectorConfiguration Configuration { get; }
    public ConnectorState State => _state;
    public Exception? LastError { get; private set; }
    public DateTimeOffset? StartedAt { get; private set; }
    public DateTimeOffset LastTransitionAt { get; private set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastActivityAt
    {
        get { var ticks = Interlocked.Read(ref _lastActivityTicks); return ticks > 0 ? new DateTimeOffset(ticks, TimeSpan.Zero) : null; }
    }
    public event Action<ConnectorInstance, ConnectorState, ConnectorState>? StateChanged;

    public ConnectorInstance(IConnectorConfiguration configuration, IInstrumentDataService data, ILoggerFactory logs)
    {
        Configuration = configuration; _data = data; _logs = logs; _logger = logs.CreateLogger<ConnectorInstance>();
    }

    public async Task StartAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (_state == ConnectorState.Running) return;
            if (_connector != null) throw new InvalidOperationException("A stopped connector instance cannot be reused.");
            _connector = new LIM.Connector.Connector(Configuration.ToConnectorOptions(), _data, _logs);
            _connector.Host.Channel.DataReceived += Activity;
            _connector.Host.Channel.DataSent += Activity;
            StartedAt = DateTimeOffset.UtcNow;
            _run = _connector.RunAsync(_stop.Token);
            Transition(ConnectorState.Running);
            _observer = ObserveAsync();
        }
        catch (Exception exception) { LastError = exception; Transition(ConnectorState.Failed); throw; }
        finally { _gate.Release(); }
    }

    private async Task ObserveAsync()
    {
        try
        {
            await _run!;
            if (!_stop.IsCancellationRequested) throw new IOException("Connector run loop stopped unexpectedly.");
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (Exception exception)
        {
            if (_stop.IsCancellationRequested) return;
            LastError = exception;
            Transition(ConnectorState.Failed);
            _logger.LogError(exception, "Connector {InstrumentId} failed", ConsumerInstrumentId);
        }
    }

    public async Task StopAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (_state == ConnectorState.Stopped) return;
            Transition(ConnectorState.Stopping);
            _stop.Cancel();
            // Сначала прекращаем транспорт, затем дожидаемся принятой обработки.
            _disposal ??= DisposeConnectorAsync();
            await _disposal.WaitAsync(ct);
            Transition(ConnectorState.Stopped);
        }
        finally { _gate.Release(); }
    }

    private async Task DisposeConnectorAsync()
    {
        if (_connector != null)
        {
            try { await _connector.DisposeAsync(); }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
            finally
            {
                _connector.Host.Channel.DataReceived -= Activity;
                _connector.Host.Channel.DataSent -= Activity;
            }
        }
        if (_observer != null) await _observer;
    }

    private void Activity(object? sender, TransportDataEventArgs data) => Interlocked.Exchange(ref _lastActivityTicks, DateTimeOffset.UtcNow.Ticks);

    private void Transition(ConnectorState state)
    {
        var previous = _state;
        _state = state; LastTransitionAt = DateTimeOffset.UtcNow;
        if (previous != state) StateChanged?.Invoke(this, previous, state);
    }
    public async ValueTask DisposeAsync() => await StopAsync(CancellationToken.None);
}
