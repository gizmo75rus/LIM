using System.Net.Sockets;
using LIM.Connector.Configuration;
using Microsoft.Extensions.Logging;

namespace LIM.Connector.Core;

/// <summary>Runs the connector as a TCP client, connecting to the instrument and reconnecting after disconnects.</summary>
public sealed class TcpChannelClient : AbstractTcpChannel
{
    public TcpChannelClient(TransportOptions options, ILogger<TcpChannelClient> logger) : base(options, logger) { }

    protected override async Task RunCoreAsync(CancellationToken ct)
    {
        var delay = Options.ReconnectDelay;
        while (!ct.IsCancellationRequested)
        {
            using var client = new TcpClient();
            try
            {
                await client.ConnectAsync(Options.Host, Options.Port, ct).ConfigureAwait(false);
                delay = Options.ReconnectDelay;
                await ReceiveAsync(client, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ct.IsCancellationRequested && ex is OperationCanceledException or IOException or SocketException or ObjectDisposedException) { break; }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
            {
                Logger.LogWarning(ex, "Connection to {Host}:{Port} failed", Options.Host, Options.Port);
            }
            await Task.Delay(delay, ct).ConfigureAwait(false);
            delay = TimeSpan.FromMilliseconds(Math.Min(delay.TotalMilliseconds * 2, Options.MaxReconnectDelay.TotalMilliseconds));
        }
    }
}
