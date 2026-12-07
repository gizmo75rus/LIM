using LIM.Connector.Behavior.MessageHandler;
using LIM.Connector.Configuration;
using LIM.Connector.Protocols.Astm;
using LIM.UnitTests.Connector.TestDoubles;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace LIM.UnitTests.Connector.MessageHandlers;

[Trait("Category", "Unit")]
public sealed class MetascanMessageHandlerTests
{
    private static MetascanMessageHandler Create(TestHost host, IInstrumentDataService data) =>
        new(host, NullLogger<MetascanMessageHandler>.Instance,
            new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data);

    [Theory]
    [InlineData(AstmTransmissionStatus.Interrupted)]
    [InlineData(AstmTransmissionStatus.Busy)]
    public async Task ExportResults_UncompletedTransmission_DoesNotCompleteBatch(AstmTransmissionStatus status)
    {
        var host = new TestHost { TransmissionOutcome = status };
        var data = new Mock<IInstrumentDataService>();
        data.Setup(service => service.GetExportResultsAsync(ConsumerInstrumentIds.Primary, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IExportResult[] { Export() });
        await using var handler = Create(host, data.Object);

        await Assert.ThrowsAsync<IOException>(() => handler.ExportResultsAsync().WaitAsync(TimeSpan.FromSeconds(3)));

        data.Verify(service => service.CompleteExportAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExportResults_PacketDelivery_CompletesGuidsOnlyAfterFullSuccess(bool fail)
    {
        var host = new TestHost { FailAfter = fail ? 4 : null };
        var result = Export();
        var data = new Mock<IInstrumentDataService>(MockBehavior.Strict);
        data.Setup(service => service.GetExportResultsAsync(ConsumerInstrumentIds.Primary, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IExportResult[] { result });
        if (!fail)
            data.Setup(service => service.CompleteExportAsync(ConsumerInstrumentIds.Primary,
                It.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { result.Id })), It.IsAny<CancellationToken>()))
                .Callback(() => Assert.Equal("L|1|N\r", host.Sent.Last())).Returns(Task.CompletedTask);
        await using var handler = Create(host, data.Object);

        if (fail) await Assert.ThrowsAsync<IOException>(() => handler.ExportResultsAsync().WaitAsync(TimeSpan.FromSeconds(3)));
        else await handler.ExportResultsAsync().WaitAsync(TimeSpan.FromSeconds(3));

        data.Verify(service => service.CompleteExportAsync(ConsumerInstrumentIds.Primary,
            It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()), fail ? Times.Never() : Times.Once());
        data.VerifyAll();
    }

    [Fact]
    public async Task Receive_MultipleOrders_PreservesSpecimenPatientAndWireCodesWithoutInventingCatalogIds()
    {
        var host = new TestHost();
        var orders = new List<IReceivedOrder>();
        var data = new Mock<IInstrumentDataService>();
        data.Setup(service => service.AcceptOrderAsync(It.IsAny<IReceivedOrder>(), It.IsAny<CancellationToken>()))
            .Callback<IReceivedOrder, CancellationToken>((order, _) => orders.Add(order)).ReturnsAsync(AcceptanceStatus.Accepted);
        await using var handler = Create(host, data.Object);

        host.Receive("H|\\^&|header\rP|1|PAT-1|||Last^First||19900101|M\r" +
            OrderRecord("BAR-1", "ORDER-1", "^^^GLU\\GLU") +
            "P|2|PAT-2|||Other^Name|||F\r" + OrderRecord("BAR-2", "ORDER-2", "^^^ALT") + "L|1|N\r");
        await handler.DrainAsync().WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Equal(2, orders.Count);
        Assert.All(orders, order => { Assert.NotEqual(Guid.Empty, order.Id); Assert.Equal(ConsumerInstrumentIds.Primary, order.Context.ConsumerInstrumentId); });
        Assert.NotEqual(orders[0].Id, orders[1].Id);
        Assert.Equal(orders[0].Context.Id, orders[1].Context.Id);
        Assert.Equal("ORDER-1", orders[0].ExternalOrderId);
        Assert.Equal("BAR-2", orders[1].Specimen.Barcode);
        Assert.Equal(new[] { "GLU", "GLU" }, orders[0].InstrumentTestCodes);
        Assert.Equal("ALT", Assert.Single(orders[1].InstrumentTestCodes));
        Assert.Equal(BiomaterialType.Serum, orders[0].Specimen.BiomaterialType);
        Assert.Equal(Sex.Male, orders[0].PatientContext.Sex);
        Assert.Equal(Sex.Female, orders[1].PatientContext.Sex);
        Assert.Null(orders[0].PatientContext.Age);
        var stored = Assert.IsType<ReceivedOrder>(orders[0]);
        Assert.Equal("19900101", stored.AdditionalData!["patientBirthDateRaw"].GetString());
        Assert.Contains("PAT-1", stored.RawMessage);
        data.Verify(service => service.GetOrdersAsync(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private static ExportResultData Export() => new()
    {
        Id = Guid.NewGuid(), ConsumerInstrumentId = ConsumerInstrumentIds.Primary, Barcode = "BAR",
        ExternalPatientId = "PAT", ExternalOrderId = "ORDER", InstrumentTestCode = "GLU",
        Value = new ResultValueData { RawValue = "5.6", Unit = "mmol/L" },
        MeasuredAt = new DateTimeOffset(2023, 1, 27, 0, 0, 0, TimeSpan.Zero)
    };

    private static string OrderRecord(string barcode, string number, string tests)
    {
        var fields = Enumerable.Repeat("", 26).ToArray();
        fields[0] = "O"; fields[1] = "1"; fields[2] = barcode; fields[3] = number; fields[4] = tests;
        fields[7] = "20230127"; fields[15] = "SERUM"; fields[25] = "N";
        return string.Join('|', fields) + "\r";
    }
}
