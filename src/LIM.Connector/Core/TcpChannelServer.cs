using System.Net;
using System.Net.Sockets;
using LIM.Connector.Configuration;
using Microsoft.Extensions.Logging;

namespace LIM.Connector.Core;

/// <summary>Runs the connector as a TCP server, accepting one active instrument connection at a time.</summary>
public sealed class TcpChannelServer : AbstractTcpChannel
{
    public TcpChannelServer(TransportOptions options, ILogger<TcpChannelServer> logger) : base(options, logger) { }

    protected override async Task RunCoreAsync(CancellationToken ct)
    {
        var addresses = await Dns.GetHostAddressesAsync(Options.Host).ConfigureAwait(false);
        var address = addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? addresses.First();
        var listener = new TcpListener(address, Options.Port);
        listener.Start();
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                try { await ReceiveAsync(client, ct).ConfigureAwait(false); }
                catch (Exception ex) when (ct.IsCancellationRequested && ex is OperationCanceledException or IOException or SocketException or ObjectDisposedException) { break; }
                catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
                {
                    Logger.LogWarning(ex, "Instrument disconnected");
                }
            }
        }
        finally { listener.Stop(); }
    }
}
