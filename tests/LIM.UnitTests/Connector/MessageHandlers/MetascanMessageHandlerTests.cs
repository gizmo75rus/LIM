using LIM.Connector.Abstraction;
using LIM.Connector.Behavior.MessageHandler;
using LIM.Connector.Configuration;
using LIM.Connector.Models;
using LIM.UnitTests.Connector.TestDoubles;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace LIM.UnitTests.Connector.MessageHandlers;

[Trait("Category", "Unit")]
public sealed class MetascanMessageHandlerTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExportResults_PacketDelivery_MarksExportedOnlyAfterFullSuccess(bool fail)
    {
        var host = new TestHost { FailAfter = fail ? 4 : null };
        var data = new Mock<IInstrumentDataService>(MockBehavior.Strict);
        data.Setup(d => d.GetResultsForExport(42)).Returns(new[]
        {
            new TaskResult { Id = 10, Barcode = "BAR", PatientExternalId = "PAT", OrderNumber = "ORDER", AnalysisCode = "GLU", Result = "5.6", Unit = "mmol/L", Date = new DateTime(2023, 1, 27) }
        });
        if (!fail) data.Setup(d => d.MarkExported(42, It.Is<IReadOnlyCollection<int>>(ids => ids.SequenceEqual(new[] { 10 }))))
            .Callback(() => Assert.Equal("L|1|N\r", host.Sent.Last()));
        await using var handler = new MetascanMessageHandler(host, NullLogger<MetascanMessageHandler>.Instance, new InstrumentOptions { Id = 42 }, data.Object);

        if (fail) await Assert.ThrowsAsync<IOException>(() => handler.ExportResultsAsync().WaitAsync(TimeSpan.FromSeconds(3)));
        else await handler.ExportResultsAsync().WaitAsync(TimeSpan.FromSeconds(3));

        data.Verify(d => d.MarkExported(42, It.IsAny<IReadOnlyCollection<int>>()), fail ? Times.Never() : Times.Once());
        data.VerifyAll();
    }

    [Fact]
    public async Task Receive_MultipleOrders_LinksEachOrderWithItsPatient()
    {
        var host = new TestHost();
        var data = new Mock<IInstrumentDataService>();
        var orders = new List<Order>();
        data.Setup(d => d.LinkOrder(It.IsAny<Order>())).Callback<Order>(orders.Add).Returns(true);
        await using var handler = new MetascanMessageHandler(host, NullLogger<MetascanMessageHandler>.Instance, new InstrumentOptions { Id = 42 }, data.Object);
        var order1 = OrderRecord("BAR-1", "ORDER-1", "^^^GLU\\^^^GLU");
        var order2 = OrderRecord("BAR-2", "ORDER-2", "^^^ALT");

        host.Receive("H|header\rP|1|PAT-1|||Last^First||19900101|M\r" + order1 + "P|2|PAT-2|||Other^Name|||F\r" + order2 + "L|1|N\r");
        host.Complete();
        await handler.DrainAsync().WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Equal(2, orders.Count);
        Assert.Equal("PAT-1", orders[0].Patient.ExternalId);
        Assert.Equal("PAT-2", orders[1].Patient.ExternalId);
        Assert.Equal("BAR-2", orders[1].Barcode);
        Assert.Single(orders[0].Analysis);
        Assert.Equal(new DateTime(1990, 1, 1), orders[0].Patient.BirthDate);
    }

    private static string OrderRecord(string barcode, string number, string analyses)
    {
        var fields = Enumerable.Repeat("", 26).ToArray();
        fields[0] = "O"; fields[1] = "1"; fields[2] = barcode; fields[3] = number; fields[4] = analyses;
        fields[7] = "20230127"; fields[15] = "SERUM"; fields[25] = "N";
        return string.Join('|', fields) + "\r";
    }
}
