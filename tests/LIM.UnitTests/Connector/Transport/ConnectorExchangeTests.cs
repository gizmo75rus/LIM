using System.Net;
using System.Net.Sockets;
using System.Text;
using LIM.Connector.Abstraction;
using LIM.Connector.Configuration;
using LIM.Connector.Models;
using LIM.UnitTests.Connector.TestDoubles;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using ConnectorRuntime = LIM.Connector.Connector;

namespace LIM.UnitTests.Connector.Transport;

[Trait("Category", "Integration")]
public sealed class ConnectorExchangeTests
{
    [Fact]
    public async Task RunAsync_MedicalSystemMessageOverTcp_SavesResultAndReturnsMllpAck()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            var saved = new List<IReceivedTestResult>();
            var data = new Mock<IInstrumentDataService>();
            data.Setup(d => d.AcceptResultAsync(It.Is<IReceivedTestResult>(item => item.ConsumerInstrumentId == ConsumerInstrumentIds.Primary), It.IsAny<CancellationToken>())).Callback<IReceivedTestResult, CancellationToken>((result, _) => saved.Add(result)).ReturnsAsync(AcceptanceStatus.Accepted);
            var options = new ConnectorOptions
            {
                Transport = new TransportOptions { Mode = TransportMode.Client, Port = ((IPEndPoint)listener.LocalEndpoint).Port },
                Instrument = new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary, Profile = InstrumentProfile.MedicalSystem }
            };
            await using var connector = new ConnectorRuntime(options, data.Object, NullLoggerFactory.Instance);
            var run = connector.RunAsync(stop.Token);
            using var peer = await listener.AcceptTcpClientAsync(stop.Token);
            var payload = Encoding.ASCII.GetBytes("\x0b" + MessageFixtures.Read("medical-result.hl7") + "\x1c\r");

            await peer.GetStream().WriteAsync(payload.AsMemory(0, 13), stop.Token);
            await peer.GetStream().WriteAsync(payload.AsMemory(13), stop.Token);
            var ack = new StringBuilder();
            var buffer = new byte[256];
            while (!ack.ToString().EndsWith("\x1c\r", StringComparison.Ordinal))
            {
                var count = await peer.GetStream().ReadAsync(buffer, stop.Token);
                Assert.NotEqual(0, count);
                ack.Append(Encoding.ASCII.GetString(buffer, 0, count));
            }
            await connector.Handler.DrainAsync(stop.Token);

            Assert.StartsWith("\x0bMSH|", ack.ToString());
            Assert.Contains("MSA|AA|MSG-1|", ack.ToString());
            Assert.Equal("5.6", Assert.Single(saved).Value!.RawValue);
            stop.Cancel();
            await run.WaitAsync(TimeSpan.FromSeconds(3));
        }
        finally { listener.Stop(); }
    }
}
