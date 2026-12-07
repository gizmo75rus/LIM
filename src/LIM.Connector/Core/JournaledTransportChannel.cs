using System.Collections.Concurrent;
using System.Text;
using System.Threading.Channels;
using LIM.Connector.Abstraction;
using LIM.Connector.Events;
using LIM.SharedKernel.Enums;
using LIM.SharedKernel.Messages;
using Microsoft.Extensions.Logging;

namespace LIM.Connector.Core;

/// <summary>Входящие байты сохраняются до передачи протоколу и его ACK.
/// Исходящие байты журналируются как попытка записи до обращения к сокету.</summary>
public sealed class JournaledTransportChannel : ITransportChannel
{
    private sealed record Signal(int Kind, long ConnectionId, string Address, ReadOnlyMemory<byte> Data,
        DateTimeOffset CapturedAt = default, long Sequence = 0, Guid Id = default);
    private readonly ITransportChannel _inner;
    private readonly IInstrumentDataService _data;
    private readonly Guid _instrument;
    private readonly InstrumentProfile _profile;
    private readonly ILogger _logger;
    private readonly Channel<Signal> _input = Channel.CreateUnbounded<Signal>(new UnboundedChannelOptions { SingleReader = true });
    private readonly ConcurrentDictionary<long, Guid> _sessions = new();
    private readonly ConcurrentDictionary<long, byte> _blocked = new();
    private readonly Task _reader;
    private long _connectionId;
    private long _sequence;
    private long _pendingBytes;
    private int _disposed;
    public JournaledTransportChannel(ITransportChannel inner, IInstrumentDataService data, Guid instrument, InstrumentProfile profile, ILogger logger)
    {
        _inner = inner; _data = data; _instrument = instrument; _profile = profile; _logger = logger;
        inner.Connected += OnConnected; inner.Disconnected += OnDisconnected;
        inner.DataReceived += OnReceived; inner.DataSent += OnSent;
        _reader = Task.Run(ReadAsync);
    }

    public bool IsConnected => _inner.IsConnected && ConnectionId == _inner.ConnectionId;
    public string? RemoteAddress => _inner.RemoteAddress;
    public Encoding Encoding => _inner.Encoding;
    public long ConnectionId => Volatile.Read(ref _connectionId);
    public Guid SessionId => _sessions.TryGetValue(ConnectionId, out var id) ? id : Guid.Empty;
    public Guid GetSessionId(long connectionId) => _sessions.GetValueOrDefault(connectionId);
    public event EventHandler<TransportDataEventArgs>? DataReceived;
    public event EventHandler<TransportDataEventArgs>? DataSent;
    public event EventHandler<string>? Connected;
    public event EventHandler<string>? Disconnected;

    private void OnConnected(object? sender, string address)
    {
        var id = _inner.ConnectionId;
        _sessions.TryAdd(id, Guid.NewGuid());
        _input.Writer.TryWrite(new Signal(0, id, address, default));
    }
    private void OnDisconnected(object? sender, string address) =>
        _input.Writer.TryWrite(new Signal(2, 0, address, default));
    private void OnSent(object? sender, TransportDataEventArgs data) => DataSent?.Invoke(this, data);
    private void OnReceived(object? sender, TransportDataEventArgs data)
    {
        if (Interlocked.Add(ref _pendingBytes, data.Data.Length) > 32 * 1024 * 1024)
        {
            Interlocked.Add(ref _pendingBytes, -data.Data.Length);
            _logger.LogError("Instrument receive journal backlog exceeded limit; closing unacknowledged connection");
            _blocked.TryAdd(data.ConnectionId, 0);
            _inner.AbortConnection(data.ConnectionId);
            return;
        }
        if (!_input.Writer.TryWrite(new Signal(1, data.ConnectionId, _inner.RemoteAddress ?? "", data.Data,
                DateTimeOffset.UtcNow, Interlocked.Increment(ref _sequence), Guid.NewGuid())))
            Interlocked.Add(ref _pendingBytes, -data.Data.Length);
    }

    private async Task ReadAsync()
    {
        await foreach (var signal in _input.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            if (signal.Kind == 0)
            {
                Volatile.Write(ref _connectionId, signal.ConnectionId);
                Connected?.Invoke(this, signal.Address);
                continue;
            }
            if (signal.Kind == 2)
            {
                Volatile.Write(ref _connectionId, 0);
                Disconnected?.Invoke(this, signal.Address);
                continue;
            }
            try
            {
                await CaptureAsync(signal.ConnectionId, signal.Data, DataDirection.Received, false, CancellationToken.None,
                    signal.CapturedAt, signal.Sequence, signal.Id).ConfigureAwait(false);
                if (!_blocked.ContainsKey(signal.ConnectionId)) DataReceived?.Invoke(this, new TransportDataEventArgs(signal.Data, signal.ConnectionId));
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Instrument bytes not accepted: local journal write failed");
                _blocked.TryAdd(signal.ConnectionId, 0);
                _inner.AbortConnection(signal.ConnectionId);
            }
            finally { Interlocked.Add(ref _pendingBytes, -signal.Data.Length); }
        }
    }

    private async Task CaptureAsync(long connection, ReadOnlyMemory<byte> bytes, DataDirection direction, bool attempt, CancellationToken ct,
        DateTimeOffset capturedAt = default, long sequence = 0, Guid id = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        await _data.CaptureRawAsync(new RawInstrumentData
        {
            Id = id == Guid.Empty ? Guid.NewGuid() : id, ConsumerInstrumentId = _instrument,
            SessionId = _sessions.GetOrAdd(connection, _ => Guid.NewGuid()),
            Profile = _profile,
            SequenceNumber = sequence == 0 ? Interlocked.Increment(ref _sequence) : sequence,
            CapturedAt = capturedAt == default ? DateTimeOffset.UtcNow : capturedAt,
            Direction = direction, Payload = bytes.ToArray(), IsWriteAttempt = attempt
        }, timeout.Token).ConfigureAwait(false);
    }

    public async ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default, long? expectedConnectionId = null)
    {
        var id = expectedConnectionId ?? _inner.ConnectionId;
        if (id <= 0 || id != _inner.ConnectionId) throw new IOException("Instrument connection changed.");
        await CaptureAsync(id, data, DataDirection.Sent, true, cancellationToken).ConfigureAwait(false);
        await _inner.WriteAsync(data, cancellationToken, id).ConfigureAwait(false);
    }

    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        try { await _inner.RunAsync(cancellationToken).ConfigureAwait(false); }
        finally { _input.Writer.TryComplete(); await _reader.ConfigureAwait(false); }
    }
    public void Disconnect() => _inner.Disconnect();
    public void AbortConnection(long? expectedConnectionId = null) => _inner.AbortConnection(expectedConnectionId);
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        await _inner.DisposeAsync().ConfigureAwait(false);
        _input.Writer.TryComplete();
        await _reader.ConfigureAwait(false);
        _inner.Connected -= OnConnected; _inner.Disconnected -= OnDisconnected;
        _inner.DataReceived -= OnReceived; _inner.DataSent -= OnSent;
    }
}
