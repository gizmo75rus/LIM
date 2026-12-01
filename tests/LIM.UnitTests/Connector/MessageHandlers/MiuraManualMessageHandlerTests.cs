using System.Text;
using LIM.Connector.Abstraction;
using LIM.Connector.Behavior.MessageHandler;
using LIM.Connector.Configuration;
using LIM.Connector.Models;
using LIM.UnitTests.Connector.TestDoubles;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace LIM.UnitTests.Connector.MessageHandlers;

[Trait("Category", "Unit")]
public sealed class MiuraManualMessageHandlerTests
{
    private static string[] Records(string fixture) => MessageFixtures.ReadWireExchange("Miura/RevF/" + fixture)
        .Where(entry => entry.Data[0] == 0x02)
        .Select(entry => Encoding.ASCII.GetString(entry.Data[2..^5])).ToArray();

    [Fact]
    public async Task Receive_ManualResultsAtLogicalBoundary_PreservesBothResultsAndComment()
    {
        var host = new TestHost();
        var data = new Mock<IInstrumentDataService>(MockBehavior.Strict);
        var checkpoints = new List<MessageCheckpoint>();
        var records = Records("results.wire");
        // TestHost already represents the logical record boundary. CR is added here only to exercise
        // the handler. Full CR-less wire support is exercised separately in MiuraHostTests.
        var message = string.Join('\r', records) + '\r';
        data.Setup(service => service.SaveCheckpoint(ConsumerInstrumentIds.Primary, It.IsAny<MessageCheckpoint>()))
            .Callback<Guid, MessageCheckpoint>((_, checkpoint) => checkpoints.Add(checkpoint));
        data.Setup(service => service.SaveMessage(ConsumerInstrumentIds.Primary, "127.0.0.1", message));
        var results = new List<InstrumentResult>();
        data.Setup(service => service.SaveResult(ConsumerInstrumentIds.Primary, It.IsAny<InstrumentResult>()))
            .Callback<Guid, InstrumentResult>((_, result) => results.Add(result));
        await using var handler = new MiuraMessageHandler(host, NullLogger<MiuraMessageHandler>.Instance, new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data.Object);
        var errors = new List<string>(); handler.Error += (_, error) => errors.Add(error);

        host.Receive(message); await handler.DrainAsync().WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Empty(errors);
        Assert.Equal(8, checkpoints.Count);
        Assert.True(checkpoints[^1].IsComplete);
        Assert.Equal("R|1|^^^f7|2.247595|mg/l|1.2000:5.3000|N||F||admin|||Miura\r", checkpoints[3].Record);
        Assert.Equal("C|1|I|BOR||\r", checkpoints[4].Record);
        Assert.Equal("R|2|^^^f1|1.1|mg/l|1.2000:3.1000|L||F||admin|||Miura\r", checkpoints[6].Record);
        Assert.Equal(new[] { "f7", "f1" }, results.Select(result => result.TestCode));
        Assert.Equal("BOR", Assert.Single(results[0].Details!.Comments).Text);
        Assert.Empty(results[1].Details!.Comments);
        data.Verify(service => service.SaveMessage(ConsumerInstrumentIds.Primary, "127.0.0.1", message), Times.Once);
        data.VerifyAll();
    }

    [Fact]
    public async Task Receive_AllOrdersQuery_UsesOrderFieldsFromManualExample()
    {
        var host = new TestHost();
        var data = new Mock<IInstrumentDataService>(MockBehavior.Strict);
        data.Setup(service => service.SaveCheckpoint(ConsumerInstrumentIds.Primary, It.IsAny<MessageCheckpoint>()));
        data.Setup(service => service.GetOrders(ConsumerInstrumentIds.Primary, null)).Returns(new[]
        {
            new Order { ConsumerInstrumentId = ConsumerInstrumentIds.Primary, Barcode = "6549909368", Biomaterial = Biomaterial.Serum, Patient = new Patient { Gender = PatientGender.Male },
                Analyses = new() { new Analysis("", "f7"), new Analysis("", "f1") } }
        });
        await using var handler = new MiuraMessageHandler(host, NullLogger<MiuraMessageHandler>.Instance, new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data.Object);

        // Synthetic Q defined by §5.8. The PDF's standalone Q example requests results (F), not orders.
        host.Receive("H|\\^&|||MIURA|||||||P||\rQ|1|ALL||ALL||||||||O\rL|1|N\r");
        host.Complete(); await handler.DrainAsync().WaitAsync(TimeSpan.FromSeconds(3));

        var expected = Records("analysis-request.wire").Where(record => record.StartsWith("O|")).Select(record => record.Split('|')).ToArray();
        var actual = host.Sent.Where(record => record.StartsWith("O|")).Select(record => record.TrimEnd('\r').Split('|')).ToArray();
        Assert.Equal(2, actual.Length);
        // Date and optional InstrumentSpecimenID are not available/identical in the current handler.
        for (var index = 0; index < actual.Length; index++)
            foreach (var field in new[] { 1, 2, 4, 5, 11, 15, 18, 25 }) Assert.Equal(expected[index][field], actual[index][field]);
        data.VerifyAll();
    }
}
