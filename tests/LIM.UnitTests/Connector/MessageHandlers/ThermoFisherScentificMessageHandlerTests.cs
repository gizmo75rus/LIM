using LIM.Connector.Abstraction;
using LIM.Connector.Behavior.MessageHandler;
using LIM.Connector.Configuration;
using LIM.Connector.Models;
using LIM.Connector.Protocols.Astm;
using LIM.UnitTests.Connector.TestDoubles;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace LIM.UnitTests.Connector.MessageHandlers;

[Trait("Category", "Unit")]
public sealed class ThermoFisherScentificMessageHandlerTests
{
    private static ThermoFisherScentificMessageHandler Create(TestHost host, IInstrumentDataService data, ThermoFisherScentificOptions? options = null)
        => new(host, NullLogger<ThermoFisherScentificMessageHandler>.Instance, new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data, options);

    // Table field numbers include the record type (unlike HL7 segment numbering).
    private static string Record(string type, int length, params (int Number, string Value)[] values)
    {
        var fields = Enumerable.Repeat("", length).ToArray(); fields[0] = type;
        foreach (var (number, value) in values) fields[number - 1] = value;
        return string.Join('|', fields);
    }
    private static string Message(params string[] records) => "H|\\^&|||1^Analyzer^8.3|||||||P\r" + string.Join('\r', records) + "\rL|1|N\r";
    private static string Query(string subject = "^BAR^3^1", string tests = "^^^ALL", string status = "O")
        => Message(Record("Q", 13, (2, "1"), (3, subject), (5, tests), (13, status)));
    private static Order Order(string barcode = "BAR", params string[] tests) => new()
    {
        Barcode = barcode,
        Biomaterial = Biomaterial.Urine,
        Patient = new Patient { ExternalId = "PAT", LastName = "Last", FirstName = "First", Gender = PatientGender.Female, BirthDate = new DateTime(1990, 2, 3) },
        Analyses = tests.Select(code => new Analysis("ignored-assay-number", code)).ToList()
    };
    private static string OrderResult(string action = "X", string sample = "BAR^2^3^1", string lot = "")
        => Record("O", 26, (2, "1"), (3, sample), (12, action), (16, "3"), (21, lot), (26, "F"));
    private static string Result(string code = "GLU", string value = "2.4", string status = "F\\R")
        => Record("R", 14, (2, "1"), (3, "^^^" + code + "^5"), (4, value), (5, "mmol/l"), (6, "1^3"), (7, "N"),
            (9, status), (11, "Automatic"), (13, "20261129124608"), (14, "Analyzer 1"));

    [Fact]
    public async Task Query_UsesSampleComponentAndWaitsForEot_MapsPatientAndOrders()
    {
        var host = new TestHost(); var data = new Mock<IInstrumentDataService>();
        data.Setup(service => service.GetOrders(ConsumerInstrumentIds.Primary, "BAR")).Returns(new[] { Order("BAR", "GLU", "ALT") });
        await using var handler = Create(host, data.Object);
        host.Receive(Query());
        await handler.DrainAsync();
        Assert.Empty(host.Sent);
        host.Complete(); await handler.DrainAsync();

        data.Verify(service => service.GetOrders(ConsumerInstrumentIds.Primary, "BAR"), Times.Once);
        var patient = Assert.Single(host.Sent, record => record.StartsWith("P|")).TrimEnd('\r').Split('|');
        Assert.Equal("PAT", patient[2]); Assert.Equal("Last First", patient[5]); Assert.Equal("19900203", patient[7]); Assert.Equal("F", patient[8]);
        var order = Assert.Single(host.Sent, record => record.StartsWith("O|")).TrimEnd('\r').Split('|');
        Assert.Equal("BAR^0^3^1", order[2]); Assert.Equal("^^^GLU\\^^^ALT", order[4]);
        Assert.Equal("A", order[11]); Assert.Equal("3", order[15]); Assert.Equal("O", order[25]);
        Assert.Equal("L|1|F\r", host.Sent.Last());
        data.Verify(service => service.MarkExported(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<int>>()), Times.Never);
    }

    [Fact]
    public async Task Query_RepeatedSamplesAndTestFilter_UsesCommonDalContract()
    {
        var host = new TestHost(); var data = new Mock<IInstrumentDataService>();
        data.Setup(service => service.GetOrders(ConsumerInstrumentIds.Primary, "BAR")).Returns(new[] { Order("BAR", "GLU", "ALT") });
        data.Setup(service => service.GetOrders(ConsumerInstrumentIds.Primary, "BAR2")).Returns(new[] { Order("BAR2", "ALT", "UREA") });
        await using var handler = Create(host, data.Object);
        host.Receive(Query("^BAR^^\\^BAR2^^", "^^^ALT")); host.Complete(); await handler.DrainAsync();
        var orders = host.Sent.Where(record => record.StartsWith("O|")).ToArray();
        Assert.Equal(2, orders.Length);
        Assert.All(orders, record => Assert.Equal("^^^ALT", record.Split('|')[4]));
        Assert.Contains(orders, record => record.Contains("BAR2^0^0^0"));
    }

    [Fact]
    public async Task Query_All_UsesAllOrdersAndOmitsMissingPatientDemographics()
    {
        var host = new TestHost(); var data = new Mock<IInstrumentDataService>();
        var order = Order("BAR", "GLU"); order.Patient = new Patient { LastName = "No identifier" }; order.Biomaterial = Biomaterial.Unknown;
        data.Setup(service => service.GetOrders(ConsumerInstrumentIds.Primary, null)).Returns(new[] { order });
        await using var handler = Create(host, data.Object);
        host.Receive(Query("^ALL^^")); host.Complete(); await handler.DrainAsync();
        Assert.Contains("P|1\r", host.Sent);
        Assert.Equal("", Assert.Single(host.Sent, record => record.StartsWith("O|")).Split('|')[15]);
        data.Verify(service => service.GetOrders(ConsumerInstrumentIds.Primary, null), Times.Once);
    }

    [Fact]
    public async Task Query_NoAssignments_ReturnsHeaderAndNormalTerminator()
    {
        var host = new TestHost(); var data = new Mock<IInstrumentDataService>();
        data.Setup(service => service.GetOrders(ConsumerInstrumentIds.Primary, "BAR")).Returns(Array.Empty<Order>());
        await using var handler = Create(host, data.Object);
        host.Receive(Query()); host.Complete(); await handler.DrainAsync();
        Assert.Equal(2, host.Sent.Count); Assert.Equal("L|1|N\r", host.Sent.Last());
    }

    [Fact]
    public async Task Query_LongTestList_SplitsAtRecordBoundariesAndUsesAddForFollowingOrders()
    {
        var host = new TestHost(); var data = new Mock<IInstrumentDataService>();
        var codes = Enumerable.Range(1, 20).Select(number => number.ToString().PadLeft(30, 'X')).ToArray();
        var order = Order("BAR", codes); order.Patient.LastName = new string('a', 40);
        data.Setup(service => service.GetOrders(ConsumerInstrumentIds.Primary, "BAR")).Returns(new[] { order });
        await using var handler = Create(host, data.Object, new() { OrderAction = 'N' });
        host.Receive(Query()); host.Complete(); await handler.DrainAsync();
        Assert.All(host.Sent, record => Assert.InRange(record.TrimEnd('\r').Length, 1, 247));
        var orders = host.Sent.Where(record => record.StartsWith("O|")).Select(record => record.Split('|')).ToArray();
        Assert.True(orders.Length > 1); Assert.Equal("N", orders[0][11]); Assert.All(orders.Skip(1), record => Assert.Equal("A", record[11]));
        Assert.Equal(codes, orders.SelectMany(record => record[4].Split('\\')).Select(test => test.Split('^')[3]));
        Assert.Equal(Enumerable.Range(1, orders.Length).Select(number => number.ToString()), orders.Select(record => record[1]));
        Assert.Equal(24, Assert.Single(host.Sent, record => record.StartsWith("P|")).Split('|')[5].Length);
    }

    [Fact]
    public async Task Query_GallerySampleTypeMapping_IsConfigurableAndCopied()
    {
        var host = new TestHost(); var data = new Mock<IInstrumentDataService>();
        data.Setup(service => service.GetOrders(ConsumerInstrumentIds.Primary, "BAR")).Returns(new[] { Order("BAR", "GLU") });
        var options = new ThermoFisherScentificOptions(); options.SampleTypes[Biomaterial.Urine] = 8;
        await using var handler = Create(host, data.Object, options);
        options.SampleTypes[Biomaterial.Urine] = 3;
        host.Receive(Query()); host.Complete(); await handler.DrainAsync();
        Assert.Equal("8", Assert.Single(host.Sent, record => record.StartsWith("O|")).Split('|')[15]);
    }

    [Fact]
    public async Task Query_MultipleOrdersForOneSample_UsesNewOnlyOnce()
    {
        var host = new TestHost(); var data = new Mock<IInstrumentDataService>();
        data.Setup(service => service.GetOrders(ConsumerInstrumentIds.Primary, "BAR")).Returns(new[] { Order("BAR", "GLU"), Order("BAR", "ALT") });
        await using var handler = Create(host, data.Object, new() { OrderAction = 'N' });
        host.Receive(Query()); host.Complete(); await handler.DrainAsync();
        var orders = host.Sent.Where(record => record.StartsWith("O|")).Select(record => record.Split('|')).ToArray();
        Assert.Equal(new[] { "N", "A" }, orders.Select(record => record[11]));
        Assert.Equal(new[] { "^^^GLU", "^^^ALT" }, orders.Select(record => record[4]));
    }

    [Theory]
    [InlineData("TEST^injection")]
    [InlineData("TEST|injection")]
    [InlineData("1234567890123456789012345678901")]
    [InlineData("Тест")]
    public async Task Query_InvalidTestFromDal_ReportsErrorBeforeSendingAnyRecords(string code)
    {
        var host = new TestHost(); var data = new Mock<IInstrumentDataService>();
        data.Setup(service => service.GetOrders(ConsumerInstrumentIds.Primary, "BAR")).Returns(new[] { Order("BAR", code) });
        await using var handler = Create(host, data.Object);
        var errors = new List<string>(); handler.Error += (_, error) => errors.Add(error);
        host.Receive(Query()); host.Complete(); await handler.DrainAsync();
        Assert.Empty(host.Sent); Assert.NotEmpty(errors);
    }

    [Theory]
    [InlineData("^BAR^rack^1", "O")]
    [InlineData("^BAR^^", "F")]
    [InlineData("PAT^BAR^^", "O")]
    [InlineData("^123456789012345678901^^", "O")]
    public async Task Query_UnsupportedOrInvalidSelector_ReportsErrorWithoutSending(string subject, string status)
    {
        var host = new TestHost(); await using var handler = Create(host, Mock.Of<IInstrumentDataService>());
        var errors = new List<string>(); handler.Error += (_, error) => errors.Add(error);
        host.Receive(Query(subject, status: status)); host.Complete(); await handler.DrainAsync();
        Assert.Empty(host.Sent); Assert.NotEmpty(errors);
    }

    [Fact]
    public async Task Query_Busy_RetriesOnlyWhenLineBecomesAvailable()
    {
        var host = new TestHost { TransmissionOutcome = AstmTransmissionStatus.Busy }; var data = new Mock<IInstrumentDataService>();
        data.Setup(service => service.GetOrders(ConsumerInstrumentIds.Primary, "BAR")).Returns(new[] { Order("BAR", "GLU") });
        await using var handler = Create(host, data.Object);
        host.Receive(Query()); host.Complete(); await handler.DrainAsync(); Assert.Empty(host.Sent);
        host.TransmissionOutcome = AstmTransmissionStatus.Completed;
        host.MakeLineAvailable(); await handler.DrainAsync();
        Assert.Single(host.Sent, record => record.StartsWith("O|"));
    }

    [Fact]
    public async Task Receive_ResultsAndComments_PreservesStatusDilutionsAndResultContextBeforeEot()
    {
        var host = new TestHost(); var data = new Mock<IInstrumentDataService>();
        var received = new List<InstrumentResult>();
        data.Setup(service => service.SaveResult(ConsumerInstrumentIds.Primary, It.IsAny<InstrumentResult>())).Callback<Guid, InstrumentResult>((_, result) => received.Add(result));
        await using var handler = Create(host, data.Object);
        host.Receive(Message("P|1|PAT", OrderResult(), Result(), "C|1|I|20 Test limit low|I", "C|2|I|Approved manually|G", Result("ALT", "", "X")));
        await handler.DrainAsync();
        Assert.Equal(2, received.Count);
        var result = received[0];
        Assert.Equal("PAT", result.PatientId); Assert.Equal("BAR", result.Barcode); Assert.Equal("GLU", result.TestCode);
        Assert.Equal("1^3", result.ReferenceRange); Assert.Equal("20261129124608", result.ObservationTime);
        var details = Assert.IsType<ResultDetails>(result.Details);
        Assert.Equal("F\\R", details.Status); Assert.Equal("5", details.DilutionFactor); Assert.Equal("2", details.ManualDilution);
        Assert.Equal("3", details.Rack); Assert.Equal("1", details.Position); Assert.Equal("Automatic", details.OperatorId);
        Assert.Equal(new[] { "I", "G" }, details.Comments.Select(comment => comment.Type));
        Assert.Equal("X", received[1].Details!.Status); Assert.Empty(received[1].Value); Assert.Empty(received[1].Details!.Comments);
        data.Verify(service => service.SaveQualityControl(It.IsAny<Guid>(), It.IsAny<QualityControlResult>()), Times.Never);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Receive_QualityControlFromHeaderOrOrder_NeverSavesAsPatientResult(bool headerFlag)
    {
        var host = new TestHost(); var data = new Mock<IInstrumentDataService>();
        QualityControlResult? saved = null;
        data.Setup(service => service.SaveQualityControl(ConsumerInstrumentIds.Primary, It.IsAny<QualityControlResult>())).Callback<Guid, QualityControlResult>((_, result) => saved = result);
        await using var handler = Create(host, data.Object);
        var message = Message("P|1", OrderResult(headerFlag ? "X" : "X\\Q", "Control_1", "LOT^2.2^0.1"), Result("Ca"));
        if (headerFlag) message = message.Replace("|||||||P\r", "|||||||Q\r");
        host.Receive(message); await handler.DrainAsync();
        Assert.NotNull(saved); Assert.Equal("Control_1", saved.Barcode); Assert.Equal("Ca", saved.TestCode);
        Assert.Equal("LOT", saved.LotNumber); Assert.Equal("2.2", saved.Mean); Assert.Equal("0.1", saved.StandardDeviation);
        Assert.Equal("F\\R", saved.Details!.Status);
        data.Verify(service => service.SaveResult(It.IsAny<Guid>(), It.IsAny<InstrumentResult>()), Times.Never);
    }

    [Theory]
    [InlineData("E105")]
    [InlineData("E222")]
    [InlineData("E999")]
    public async Task Receive_OrderErrorEcho_ReportsApplicationErrorWithoutCreatingOrder(string code)
    {
        var host = new TestHost(); var data = new Mock<IInstrumentDataService>();
        await using var handler = Create(host, data.Object); var errors = new List<string>(); handler.Error += (_, error) => errors.Add(error);
        host.Receive(Message("P|1", OrderResult("C"), $"C|1|I|{code}|G")); await handler.DrainAsync();
        Assert.Contains(errors, error => error.Contains(code));
        data.Verify(service => service.SaveMessage(ConsumerInstrumentIds.Primary, "127.0.0.1", It.IsAny<string>()), Times.Once);
        data.Verify(service => service.LinkOrder(It.IsAny<Order>()), Times.Never);
        data.Verify(service => service.SaveResult(It.IsAny<Guid>(), It.IsAny<InstrumentResult>()), Times.Never);
    }

    [Fact]
    public async Task Receive_ErrorWithoutOrder_IsNotLost()
    {
        var host = new TestHost(); var data = new Mock<IInstrumentDataService>();
        await using var handler = Create(host, data.Object); var errors = new List<string>(); handler.Error += (_, error) => errors.Add(error);
        host.Receive(Message("C|1|I|E1|G")); await handler.DrainAsync();
        Assert.Contains(errors, error => error.Contains("E1"));
        data.Verify(service => service.SaveMessage(ConsumerInstrumentIds.Primary, "127.0.0.1", It.IsAny<string>()), Times.Once);
    }

    [Theory]
    [InlineData("T")]
    [InlineData("R")]
    [InlineData("E")]
    [InlineData("Q")]
    public async Task Receive_AbnormalTerminator_DoesNotApplyResults(string termination)
    {
        var host = new TestHost(); var data = new Mock<IInstrumentDataService>();
        await using var handler = Create(host, data.Object); var errors = new List<string>(); handler.Error += (_, error) => errors.Add(error);
        host.Receive(Message("P|1", OrderResult(), Result()).Replace("L|1|N", "L|1|" + termination)); await handler.DrainAsync();
        Assert.NotEmpty(errors); data.Verify(service => service.SaveResult(It.IsAny<Guid>(), It.IsAny<InstrumentResult>()), Times.Never);
    }

    [Fact]
    public async Task Receive_OverlongRecord_ReportsErrorWithoutSavingItAsCheckpoint()
    {
        var host = new TestHost(); var data = new Mock<IInstrumentDataService>();
        await using var handler = Create(host, data.Object); var errors = new List<string>(); handler.Error += (_, error) => errors.Add(error);
        host.Receive(Message("C|1|I|" + new string('x', 240) + "|I")); await handler.DrainAsync();
        Assert.Contains(errors, error => error.Contains("247"));
        data.Verify(service => service.SaveCheckpoint(ConsumerInstrumentIds.Primary, It.Is<MessageCheckpoint>(checkpoint => checkpoint.Record.StartsWith("C|"))), Times.Never);
    }

    [Fact]
    public async Task Receive_CustomDelimiters_ParsesTestsAndRepeatedQcActions()
    {
        var host = new TestHost(); var data = new Mock<IInstrumentDataService>();
        await using var handler = Create(host, data.Object);
        var message = Message("P|1", OrderResult("X\\Q", "QC"), Result())
            .Replace('|', '!').Replace('\\', '~').Replace('^', '%').Replace('&', '?');
        host.Receive(message); await handler.DrainAsync();
        data.Verify(service => service.SaveQualityControl(ConsumerInstrumentIds.Primary, It.Is<QualityControlResult>(result =>
            result.TestCode == "GLU" && result.Details!.Status == "F~R")), Times.Once);
        data.Verify(service => service.SaveResult(It.IsAny<Guid>(), It.IsAny<InstrumentResult>()), Times.Never);
    }

    [Fact]
    public async Task Receive_LaterMalformedResult_ValidatesWholeMessageBeforeApplyingAnyResults()
    {
        var host = new TestHost(); var data = new Mock<IInstrumentDataService>();
        await using var handler = Create(host, data.Object); var errors = new List<string>(); handler.Error += (_, error) => errors.Add(error);
        host.Receive(Message("P|1", OrderResult(), Result(), "R|2|missing-component|2.5")); await handler.DrainAsync();
        Assert.NotEmpty(errors);
        data.Verify(service => service.SaveResult(It.IsAny<Guid>(), It.IsAny<InstrumentResult>()), Times.Never);
        data.Verify(service => service.SaveMessage(ConsumerInstrumentIds.Primary, "127.0.0.1", It.IsAny<string>()), Times.Once);
    }
}
