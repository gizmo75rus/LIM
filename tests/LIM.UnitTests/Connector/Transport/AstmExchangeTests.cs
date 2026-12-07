using LIM.UnitTests.Connector.TestDoubles;
using System.Net;
using System.Net.Sockets;
using System.Text;
using LIM.Connector.Abstraction;
using LIM.Connector.Configuration;
using LIM.Connector.Models;
using Moq;
using Microsoft.Extensions.Logging.Abstractions;
using ConnectorRuntime = LIM.Connector.Connector;

namespace LIM.UnitTests.Connector.Transport;

[Trait("Category", "Integration")]
public sealed class AstmExchangeTests
{
    private const char STX = '\u0002', ETX = '\u0003', EOT = '\u0004', ENQ = '\u0005', ACK = '\u0006', LF = '\u000A';

    [Theory]
    [InlineData(TransportMode.Client, InstrumentProfile.Saphir400)]
    [InlineData(TransportMode.Server, InstrumentProfile.Saphir400)]
    [InlineData(TransportMode.Client, InstrumentProfile.ThermoFisherScentific)]
    [InlineData(TransportMode.Server, InstrumentProfile.ThermoFisherScentific)]
    [InlineData(TransportMode.Client, InstrumentProfile.Miura)]
    [InlineData(TransportMode.Server, InstrumentProfile.Miura)]
    public async Task RunAsync_BarcodeQueryOverTcp_CompletesOneNegotiatedReply(TransportMode mode, InstrumentProfile profile)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        if (mode == TransportMode.Server) listener.Stop();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            var data = new Mock<IInstrumentDataService>();
            data.Setup(service => service.GetOrdersAsync(ConsumerInstrumentIds.Primary, "BAR", It.IsAny<CancellationToken>())).ReturnsAsync(TestAssignments.Combine(new[] { TestAssignments.Create(ConsumerInstrumentIds.Primary, "BAR", BiomaterialType.Serum, Sex.Unknown, ("1", profile == InstrumentProfile.Miura ? "f7" : "GLU")) }));
            var options = new ConnectorOptions
            {
                Transport = new TransportOptions { Mode = mode, Port = port },
                Instrument = new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary, Profile = profile }
            };
            await using var connector = new ConnectorRuntime(options, data.Object, NullLoggerFactory.Instance);
            var run = connector.RunAsync(timeout.Token);
            using var peer = mode == TransportMode.Client
                ? await listener.AcceptTcpClientAsync(timeout.Token)
                : await ConnectAsync(port, timeout.Token);
            var stream = peer.GetStream();

            await WriteControlAsync(stream, ENQ, timeout.Token);
            Assert.Equal(ACK, await ReadControlAsync(stream, timeout.Token));
            var query = profile switch
            {
                InstrumentProfile.Saphir400 => "Q|1|^BAR\r",
                InstrumentProfile.Miura => "Q|1|BAR||ALL||||||||O",
                _ => "Q|1|^BAR^3^1||^^^ALL||||||||O\r"
            };
            await SendRecordAsync(stream, 1, profile == InstrumentProfile.Miura ? "H|\\^&|QUERY-1" : "H|\\^&|QUERY-1\r", timeout.Token);
            await SendRecordAsync(stream, 2, query, timeout.Token);
            await SendRecordAsync(stream, 3, profile == InstrumentProfile.Miura ? "L|1|N" : "L|1|N\r", timeout.Token);
            await WriteControlAsync(stream, EOT, timeout.Token);

            Assert.Equal(ENQ, await ReadControlAsync(stream, timeout.Token));
            await WriteControlAsync(stream, ACK, timeout.Token);
            var records = new List<string>();
            while (true)
            {
                var control = await ReadControlAsync(stream, timeout.Token);
                if (control == EOT) break;
                Assert.Equal(STX, control);
                var wire = new List<byte> { (byte)control };
                do { wire.Add((byte)await ReadControlAsync(stream, timeout.Token)); } while (wire[^1] != LF);
                var checksum = (wire.Skip(1).Take(wire.Count - 5).Sum(value => (int)value) & 255).ToString("X2");
                Assert.Equal(checksum, Encoding.ASCII.GetString(wire.Skip(wire.Count - 4).Take(2).ToArray()));
                records.Add(connector.Host.Channel.Encoding.GetString(wire.Skip(2).Take(wire.Count - 7).ToArray()));
                await WriteControlAsync(stream, ACK, timeout.Token);
            }

            if (profile == InstrumentProfile.Saphir400)
            {
                Assert.Contains(records, record => record.StartsWith("O|1|BAR|0|^^^1^GLU^0|"));
                Assert.Equal("L|1|N\r", records[^1]);
            }
            else if (profile == InstrumentProfile.Miura)
            {
                Assert.Contains(records, record => record.StartsWith("O|1|BAR||^^^f7|"));
                Assert.All(records, record => Assert.DoesNotContain('\r', record));
                Assert.Equal("L|1|N", records[^1]);
            }
            else
            {
                Assert.Contains(records, record => record.StartsWith("O|1|BAR^0^3^1||^^^GLU|"));
                Assert.Contains("P|1\r", records);
                Assert.Equal("L|1|F\r", records[^1]);
            }
            data.Verify(service => service.SaveRecordAsync(It.Is<IProtocolRecord>(item => item.Context.ConsumerInstrumentId == ConsumerInstrumentIds.Primary && (item.IsComplete)), It.IsAny<CancellationToken>()), Times.Once);
            timeout.Cancel();
            await run.WaitAsync(TimeSpan.FromSeconds(3));
        }
        finally { listener.Stop(); }
    }

    [Fact]
    public async Task Dispose_CompletedMessageWithoutEotAndPartialTail_PreservesAcceptedData()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            var data = new Mock<IInstrumentDataService>();
            var saved = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var secondHeader = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            data.Setup(service => service.SaveMessageAsync(It.Is<IReceivedInstrumentMessage>(item => (item.Context.ConsumerInstrumentId == ConsumerInstrumentIds.Primary)), It.IsAny<CancellationToken>())).Callback(() => saved.TrySetResult(true)).ReturnsAsync(AcceptanceStatus.Accepted);
            data.Setup(service => service.SaveRecordAsync(It.Is<IProtocolRecord>(item => item.Context.ConsumerInstrumentId == ConsumerInstrumentIds.Primary && (item.Context.ExternalMessageId == "MESSAGE-2")), It.IsAny<CancellationToken>()))
                .Callback(() => secondHeader.TrySetResult(true)).ReturnsAsync(AcceptanceStatus.Accepted);
            var options = new ConnectorOptions
            {
                Transport = new TransportOptions { Mode = TransportMode.Client, Port = ((IPEndPoint)listener.LocalEndpoint).Port },
                Instrument = new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary, Profile = InstrumentProfile.DefaultAstm }
            };
            await using var connector = new ConnectorRuntime(options, data.Object, NullLoggerFactory.Instance);
            var run = connector.RunAsync(timeout.Token);
            using var peer = await listener.AcceptTcpClientAsync(timeout.Token);
            var stream = peer.GetStream();
            await WriteControlAsync(stream, ENQ, timeout.Token);
            Assert.Equal(ACK, await ReadControlAsync(stream, timeout.Token));
            var records = new[] { "H|\\^&|MESSAGE-1\r", "P|1\r", "O|1|BAR\r", "R|1|GLU|5.6\r", "L|1|N\r" };
            for (var index = 0; index < records.Length; index++) await SendRecordAsync(stream, index + 1, records[index], timeout.Token);
            await saved.Task.WaitAsync(timeout.Token); // No EOT has been sent.
            await SendRecordAsync(stream, 6, "H|\\^&|MESSAGE-2\r", timeout.Token);
            await secondHeader.Task.WaitAsync(timeout.Token);
            await stream.WriteAsync(Encoding.ASCII.GetBytes(STX + "7P|partial"), timeout.Token);

            await connector.DisposeAsync();
            await run.WaitAsync(timeout.Token);

            data.Verify(service => service.SaveMessageAsync(It.Is<IReceivedInstrumentMessage>(item => (item.Context.ConsumerInstrumentId == ConsumerInstrumentIds.Primary)), It.IsAny<CancellationToken>()), Times.Once);
            data.Verify(service => service.SaveRecordAsync(It.Is<IProtocolRecord>(item => item.Context.ConsumerInstrumentId == ConsumerInstrumentIds.Primary && (item.Context.ExternalMessageId == "MESSAGE-1" && item.IsComplete)), It.IsAny<CancellationToken>()), Times.Once);
            data.Verify(service => service.SaveRecordAsync(It.Is<IProtocolRecord>(item => item.Context.ConsumerInstrumentId == ConsumerInstrumentIds.Primary && (item.Context.ExternalMessageId == "MESSAGE-2" && item.IsComplete)), It.IsAny<CancellationToken>()), Times.Never);
        }
        finally { listener.Stop(); }
    }

    [Fact]
    public async Task RunAsync_ThermoFisherResultInWindows1252_SavesCommentsBeforeEot()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            var saved = new TaskCompletionSource<IReceivedTestResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            var data = new Mock<IInstrumentDataService>();
            data.Setup(service => service.AcceptResultAsync(It.Is<IReceivedTestResult>(item => item.ConsumerInstrumentId == ConsumerInstrumentIds.Primary), It.IsAny<CancellationToken>()))
                .Callback<IReceivedTestResult, CancellationToken>((result, _) => saved.TrySetResult(result)).ReturnsAsync(AcceptanceStatus.Accepted);
            var options = new ConnectorOptions
            {
                Transport = new TransportOptions { Mode = TransportMode.Client, Port = ((IPEndPoint)listener.LocalEndpoint).Port },
                Instrument = new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary, Profile = InstrumentProfile.ThermoFisherScentific }
            };
            await using var connector = new ConnectorRuntime(options, data.Object, NullLoggerFactory.Instance);
            var run = connector.RunAsync(timeout.Token);
            using var peer = await listener.AcceptTcpClientAsync(timeout.Token);
            var stream = peer.GetStream();
            await WriteControlAsync(stream, ENQ, timeout.Token);
            Assert.Equal(ACK, await ReadControlAsync(stream, timeout.Token));
            var records = new[]
            {
                "H|\\^&|||1^Analyzer^8.3|||||||P\r", "P|1|PAT\r", "O|1|BAR^0^3^1\r",
                "R|1|^^^GLU^0|2.4|µmol/l||N||F\r", "C|1|I|“approved” €|G\r", "L|1|N\r"
            };
            for (var index = 0; index < records.Length; index++)
                await SendRecordAsync(stream, index + 1, records[index], timeout.Token, connector.Host.Channel.Encoding);
            var result = await saved.Task.WaitAsync(timeout.Token);
            Assert.Equal("µmol/l", result.Value!.Unit);
            Assert.Equal("“approved” €", Assert.Single(result.Details!.Comments).Text);
            await WriteControlAsync(stream, EOT, timeout.Token);
            timeout.Cancel();
            await run.WaitAsync(TimeSpan.FromSeconds(3));
        }
        finally { listener.Stop(); }
    }

    private static async Task SendRecordAsync(NetworkStream stream, int number, string record, CancellationToken token, Encoding? encoding = null)
    {
        encoding ??= Encoding.Latin1;
        var body = number + record + ETX;
        var checksum = (encoding.GetBytes(body).Sum(value => (int)value) & 255).ToString("X2");
        var wire = encoding.GetBytes($"{STX}{body}{checksum}\r\n");
        // Exercise framing independently of TCP packet boundaries.
        await stream.WriteAsync(wire.AsMemory(0, 3), token);
        await stream.WriteAsync(wire.AsMemory(3), token);
        Assert.Equal(ACK, await ReadControlAsync(stream, token));
    }
    private static Task WriteControlAsync(NetworkStream stream, char value, CancellationToken token)
        => stream.WriteAsync(new[] { (byte)value }, token).AsTask();
    private static async Task<char> ReadControlAsync(NetworkStream stream, CancellationToken token)
    {
        var buffer = new byte[1];
        await stream.ReadExactlyAsync(buffer, token);
        return (char)buffer[0];
    }
    private static async Task<TcpClient> ConnectAsync(int port, CancellationToken token)
    {
        while (true)
        {
            var client = new TcpClient();
            try { await client.ConnectAsync(IPAddress.Loopback, port, token); return client; }
            catch (SocketException) { client.Dispose(); await Task.Delay(10, token); }
            catch { client.Dispose(); throw; }
        }
    }
}
