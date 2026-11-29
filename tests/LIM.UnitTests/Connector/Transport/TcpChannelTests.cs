using System.Net;
using System.Net.Sockets;
using System.Text;
using LIM.Connector.Configuration;
using LIM.Connector.Core;
using Microsoft.Extensions.Logging.Abstractions;

namespace LIM.UnitTests.Connector.Transport;

[Trait("Category", "Integration")]
public sealed class TcpChannelTests
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task RunAsync_Utf8CharacterSplitAcrossReads_PreservesText()
    {
        // Arrange
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var stop = new CancellationTokenSource(TestTimeout);
        try
        {
            var options = new TransportOptions { Port = ((IPEndPoint)listener.LocalEndpoint).Port, Encoding = new UTF8Encoding(false) };
            await using var channel = new TcpChannelClient(options, NullLogger<TcpChannelClient>.Instance);
            var first = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var second = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var text = new StringBuilder();
            channel.DataReceived += (_, e) =>
            {
                text.Append(e.Data);
                if (text.Length >= 1) first.TrySetResult(text.ToString(0, 1));
                if (text.Length == 3) second.TrySetResult(text.ToString(1, 2));
            };
            var run = channel.RunAsync(stop.Token);
            using var peer = await listener.AcceptTcpClientAsync(stop.Token);

            // Act: the first read ends with the first byte of Ж.
            await peer.GetStream().WriteAsync(new byte[] { 0x41, 0xD0 }, stop.Token);
            Assert.Equal("A", await first.Task.WaitAsync(stop.Token));
            await peer.GetStream().WriteAsync(new byte[] { 0x96, 0x42 }, stop.Token);
            var remaining = await second.Task.WaitAsync(stop.Token);
            await channel.WriteAsync("ответ", stop.Token);
            var buffer = new byte[Encoding.UTF8.GetByteCount("ответ")];
            await peer.GetStream().ReadExactlyAsync(buffer, stop.Token);

            // Assert
            Assert.Equal("ЖB", remaining);
            Assert.Equal("ответ", Encoding.UTF8.GetString(buffer));
            channel.Disconnect();
            await run.WaitAsync(stop.Token);
            Assert.False(channel.IsConnected);
        }
        finally { listener.Stop(); }
    }

    [Fact]
    public async Task RunAsync_PeerDisconnects_ReconnectsAndStopsWithoutAnotherConnection()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var stop = new CancellationTokenSource(TestTimeout);
        try
        {
            var options = new TransportOptions { Port = ((IPEndPoint)listener.LocalEndpoint).Port, ReconnectDelay = TimeSpan.FromMilliseconds(10) };
            await using var channel = new TcpChannelClient(options, NullLogger<TcpChannelClient>.Instance);
            var reconnected = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var connections = 0;
            channel.Connected += (_, _) => { if (Interlocked.Increment(ref connections) == 2) reconnected.TrySetResult(true); };

            var run = channel.RunAsync(stop.Token);
            var first = await listener.AcceptTcpClientAsync(stop.Token);
            first.Dispose();
            using var second = await listener.AcceptTcpClientAsync(stop.Token);
            await reconnected.Task.WaitAsync(stop.Token);
            channel.Disconnect();
            await run.WaitAsync(stop.Token);

            Assert.Equal(2, connections);
            Assert.False(channel.IsConnected);
            Assert.False(listener.Pending());
        }
        finally { listener.Stop(); }
    }

    [Fact]
    public async Task RunAsync_ServerAcceptsSequentialClients_ResetsConnectionState()
    {
        // Reserve an ephemeral port, then release it for the connector's listener.
        var reservation = new TcpListener(IPAddress.Loopback, 0);
        reservation.Start();
        var port = ((IPEndPoint)reservation.LocalEndpoint).Port;
        reservation.Stop();
        using var stop = new CancellationTokenSource(TestTimeout);
        await using var channel = new TcpChannelServerV3(new TransportOptions { Port = port }, NullLogger<TcpChannelServerV3>.Instance);
        var firstData = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondData = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        channel.DataReceived += (_, e) => { if (!firstData.TrySetResult(e.Data)) secondData.TrySetResult(e.Data); };
        var run = channel.RunAsync(stop.Token);

        using (var first = await ConnectAsync(port, stop.Token))
        {
            await first.GetStream().WriteAsync(Encoding.ASCII.GetBytes("first"), stop.Token);
            Assert.Equal("first", await firstData.Task.WaitAsync(stop.Token));
        }
        using (var second = await ConnectAsync(port, stop.Token))
        {
            await second.GetStream().WriteAsync(Encoding.ASCII.GetBytes("second"), stop.Token);
            Assert.Equal("second", await secondData.Task.WaitAsync(stop.Token));
        }
        channel.Disconnect();
        await run.WaitAsync(stop.Token);

        Assert.False(channel.IsConnected);
    }

    private static async Task<TcpClient> ConnectAsync(int port, CancellationToken ct)
    {
        while (true)
        {
            var client = new TcpClient();
            try { await client.ConnectAsync(IPAddress.Loopback, port, ct); return client; }
            catch (SocketException) { client.Dispose(); await Task.Delay(TimeSpan.FromMilliseconds(10), ct); }
            catch { client.Dispose(); throw; }
        }
    }
}
