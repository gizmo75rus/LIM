using LIM.Connector.Abstraction;
using LIM.Connector.Configuration;
using LIM.SharedKernel.Contracts;
using LIM.SharedKernel.Enums;
using Microsoft.Extensions.Logging;

namespace LIM.ConnectorHost.Connectors;

/// <summary>
/// Обёртка над LIM.Connector.Connector с отслеживанием состояния.
/// </summary>
public sealed class ConnectorInstance : IAsyncDisposable
{
    private LIM.Connector.Connector? _connector;
    private Task? _runTask;
    private readonly object _stateLock = new();
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<ConnectorInstance> _logger;
    private readonly IInstrumentDataService _instrumentDataService;
    private readonly ConnectorOptions _options;

    public Guid ConsumerInstrumentId { get; }
    public IConnectorConfiguration Configuration { get; }
    public ConnectorState State { get; private set; } = ConnectorState.Created;
    public Exception? LastError { get; private set; }
    public DateTime StartedAt { get; private set; }
    public DateTime LastTransitionAt { get; private set; }

    public ConnectorInstance(
        IConnectorConfiguration configuration,
        ConnectorOptions options,
        IInstrumentDataService instrumentDataService)
    {
        Configuration = configuration;
        _options = options;
        _instrumentDataService = instrumentDataService;
        _loggerFactory = new LoggerFactory();
        _logger = _loggerFactory.CreateLogger<ConnectorInstance>();
        ConsumerInstrumentId = configuration.ConsumerInstrumentId;
        LastTransitionAt = DateTime.UtcNow;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        lock (_stateLock)
        {
            if (State == ConnectorState.Running)
            {
                _logger.LogDebug("Instrument {InstrumentId} is already running", ConsumerInstrumentId);
                return _runTask ?? Task.CompletedTask;
            }

            TransitionTo(ConnectorState.Running);
        }

        try
        {
            _connector = new Connector.Connector(_options, _instrumentDataService, _loggerFactory);
            StartedAt = DateTime.UtcNow;
            _runTask = _connector.RunAsync(cancellationToken);
            _logger.LogInformation("Instrument {InstrumentId} started at {Address}:{Port}",
                ConsumerInstrumentId, _options.Transport.Host, _options.Transport.Port);
        }
        catch (Exception ex)
        {
            lock (_stateLock)
            {
                TransitionTo(ConnectorState.Failed);
                LastError = ex;
            }
            _logger.LogError(ex, "Instrument {InstrumentId} failed to start", ConsumerInstrumentId);
            throw;
        }

        return _runTask;
    }

    /// <summary>
    /// Останавливает коннектор.
    /// </summary>
    /// <param name="finalState">Состояние, в которое перейдёт коннектор после остановки.</param>
    /// <param name="cancellationToken">Токен отмены.</param>
    public async Task StopAsync(ConnectorState finalState, CancellationToken cancellationToken)
    {
        lock (_stateLock)
        {
            if (State == ConnectorState.Stopped || State == ConnectorState.Stopping)
                return;

            TransitionTo(ConnectorState.Stopping);
        }

        try
        {
            if (_runTask != null)
            {
                await _runTask.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
            }

            if (_connector != null)
            {
                await _connector.DisposeAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error stopping instrument {InstrumentId}", ConsumerInstrumentId);
        }
        finally
        {
            lock (_stateLock)
            {
                TransitionTo(finalState);
            }
        }
    }

    private void TransitionTo(ConnectorState newState)
    {
        var oldState = State;
        State = newState;
        LastTransitionAt = DateTime.UtcNow;
        _logger.LogDebug("Instrument {InstrumentId} state: {OldState} -> {NewState}",
            ConsumerInstrumentId, oldState, newState);
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync(ConnectorState.Stopped, CancellationToken.None);
    }
}
