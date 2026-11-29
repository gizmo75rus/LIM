using System.Net.Sockets;
using System.Text;
using LIM.Connector.Abstraction;
using LIM.Connector.Configuration;
using LIM.Connector.Events;
using Microsoft.Extensions.Logging;

namespace LIM.Connector.Core;

public abstract class AbstractTcpChannel : ITransportChannel
{
    private sealed record Connection(TcpClient Client, long Id, string Address);
    protected readonly TransportOptions Options;
    protected readonly ILogger Logger;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _writeLock = new(1);
    private Connection? _connection;
    private long _nextConnectionId;
    private int _running;
    private bool _disposed;
    private Task? _runTask;
    public bool IsConnected => Volatile.Read(ref _connection) != null;
    public string? RemoteAddress => Volatile.Read(ref _connection)?.Address;
    public long ConnectionId => Volatile.Read(ref _connection)?.Id ?? 0;
    public Encoding Encoding => Options.Encoding;
    public event EventHandler<TransportDataEventArgs>? DataReceived;
    public event EventHandler<TransportDataEventArgs>? DataSent;
    public event EventHandler<string>? Connected;
    public event EventHandler<string>? Disconnected;

    protected AbstractTcpChannel(TransportOptions options, ILogger logger)
    {
        options.Validate(); Options = options; Logger = logger;
    }

    public Task RunAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed) throw new ObjectDisposedException(GetType().Name);
        if (Interlocked.Exchange(ref _running, 1) != 0) throw new InvalidOperationException("Channel is already running.");
        return _runTask = RunLinkedAsync(cancellationToken);
    }
    private async Task RunLinkedAsync(CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stop.Token);
        try { await RunCoreAsync(linked.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (linked.IsCancellationRequested) { }
        finally { Interlocked.Exchange(ref _running, 0); }
    }
    protected abstract Task RunCoreAsync(CancellationToken ct);

    protected async Task ReceiveAsync(TcpClient client, CancellationToken ct)
    {
        var address = ((System.Net.IPEndPoint)client.Client.RemoteEndPoint!).Address.ToString();
        var connection = new Connection(client, Interlocked.Increment(ref _nextConnectionId), address);
        Volatile.Write(ref _connection, connection);
        var bytes = new byte[8192];
        try
        {
            client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
            Connected?.Invoke(this, address);
            var stream = client.GetStream();
            while (!ct.IsCancellationRequested)
            {
                var count = await stream.ReadAsync(bytes.AsMemory(), ct).ConfigureAwait(false);
                if (count == 0) break;
                // Event args own a copy: a protocol actor may consume it after the next read.
                DataReceived?.Invoke(this, new TransportDataEventArgs(bytes.AsMemory(0, count), connection.Id));
            }
        }
        finally
        {
            Interlocked.CompareExchange(ref _connection, null, connection);
            client.Dispose();
            Disconnected?.Invoke(this, address);
        }
    }

    public async ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default, long? expectedConnectionId = null)
    {
        if (_disposed) throw new ObjectDisposedException(GetType().Name);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stop.Token);
        await _writeLock.WaitAsync(linked.Token).ConfigureAwait(false);
        try
        {
            var connection = Volatile.Read(ref _connection) ?? throw new IOException("Channel is disconnected.");
            if (expectedConnectionId.HasValue && expectedConnectionId != connection.Id)
                throw new IOException("Physical TCP connection changed before sending.");
            await connection.Client.GetStream().WriteAsync(data, linked.Token).ConfigureAwait(false);
            DataSent?.Invoke(this, new TransportDataEventArgs(data, connection.Id));
        }
        finally { _writeLock.Release(); }
    }
    public virtual void Disconnect()
    {
        if (_disposed) return;
        _stop.Cancel();
        Volatile.Read(ref _connection)?.Client.Dispose();
    }
    public void AbortConnection(long? expectedConnectionId = null)
    {
        var connection = Volatile.Read(ref _connection);
        if (connection == null || (expectedConnectionId.HasValue && expectedConnectionId != connection.Id)) return;
        if (ReferenceEquals(Interlocked.CompareExchange(ref _connection, null, connection), connection)) connection.Client.Dispose();
    }
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        Disconnect(); _disposed = true;
        try { if (_runTask != null) await _runTask.ConfigureAwait(false); }
        finally
        {
            // Let an in-flight writer release the semaphore before disposing the CTS.
            await _writeLock.WaitAsync().ConfigureAwait(false);
            _writeLock.Release();
            _stop.Dispose();
        }
    }
}
