using System.Net.Sockets;
using System.Text;
using LIM.Connector.Abstraction;
using LIM.Connector.Configuration;
using LIM.Connector.Events;
using Microsoft.Extensions.Logging;

namespace LIM.Connector.Core;

public abstract class AbstractTcpChannel : ITransportChannel
{
    protected readonly TransportOptions Options;
    protected readonly ILogger Logger;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _writeLock = new(1);
    private TcpClient? _client;
    private int _running;
    private bool _disposed;
    private Task? _runTask;
    public bool IsConnected => _client != null;
    public string? RemoteAddress { get; private set; }
    public Encoding Encoding => Options.Encoding;
    public event EventHandler<ChannelDataEventArgs>? DataReceived;
    public event EventHandler<ChannelDataEventArgs>? DataSent;
    public event EventHandler<string>? Connected;
    public event EventHandler<string>? Disconnected;

    protected AbstractTcpChannel(TransportOptions options, ILogger logger)
    {
        options.Validate();
        Options = options;
        Logger = logger;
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
        _client = client;
        client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
        RemoteAddress = ((System.Net.IPEndPoint)client.Client.RemoteEndPoint!).Address.ToString();
        var bytes = new byte[8192];
        var chars = new char[Options.Encoding.GetMaxCharCount(bytes.Length)];
        var decoder = Options.Encoding.GetDecoder();
        try
        {
            Connected?.Invoke(this, RemoteAddress);
            var stream = client.GetStream();
            while (!ct.IsCancellationRequested)
            {
                var count = await stream.ReadAsync(bytes.AsMemory(), ct).ConfigureAwait(false);
                if (count == 0) break;
                var length = decoder.GetChars(bytes, 0, count, chars, 0, false);
                if (length == 0) continue;
                var data = new string(chars, 0, length);
                DataReceived?.Invoke(this, new ChannelDataEventArgs(data, data));
            }
        }
        finally
        {
            _client = null;
            client.Dispose();
            Disconnected?.Invoke(this, RemoteAddress ?? "Disconnected");
            RemoteAddress = null;
        }
    }

    public async ValueTask WriteAsync(string data, CancellationToken cancellationToken = default)
    {
        if (_disposed) throw new ObjectDisposedException(GetType().Name);
        ArgumentNullException.ThrowIfNull(data);
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var client = _client ?? throw new IOException("Channel is disconnected.");
            var bytes = Options.Encoding.GetBytes(data);
            await client.GetStream().WriteAsync(bytes.AsMemory(), cancellationToken).ConfigureAwait(false);
            DataSent?.Invoke(this, new ChannelDataEventArgs(data, data));
        }
        finally { _writeLock.Release(); }
    }

    public virtual void Disconnect()
    {
        if (_disposed) return;
        _stop.Cancel();
        _client?.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        Disconnect();
        _disposed = true;
        try { if (_runTask != null) await _runTask.ConfigureAwait(false); }
        finally { _stop.Dispose(); _writeLock.Dispose(); }
    }
}
