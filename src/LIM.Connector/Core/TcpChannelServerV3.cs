using System.Net;
using System.Net.Sockets;
using LIM.Connector.Configuration;
using Microsoft.Extensions.Logging;

namespace LIM.Connector.Core;

/// <summary>One active instrument connection at a time, matching the V3 driver.</summary>
public sealed class TcpChannelServerV3 : AbstractTcpChannel
{
    public TcpChannelServerV3(TransportOptions options, ILogger<TcpChannelServerV3> logger) : base(options, logger) { }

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
                catch (Exception ex) when (ex is IOException or SocketException)
                {
                    Logger.LogWarning(ex, "Instrument disconnected");
                }
            }
        }
        finally { listener.Stop(); }
    }
}
