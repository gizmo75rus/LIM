using LIM.Connector.Abstraction;
using LIM.Connector.Behavior.MessageHandler;
using LIM.Connector.Configuration;
using LIM.Connector.Models;
using LIM.UnitTests.Connector.TestDoubles;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace LIM.UnitTests.Connector.MessageHandlers;

[Trait("Category", "Unit")]
public sealed class Hl7MessageHandlerTests
{
    [Fact]
    public async Task Receive_MedicalSystemResult_MapsFieldsAndAcknowledgesAfterSaving()
    {
        var host = new TestHost();
        var raw = MessageFixtures.Read("medical-result.hl7");
        var data = new Mock<IInstrumentDataService>(MockBehavior.Strict);
        data.Setup(d => d.SaveResult(ConsumerInstrumentIds.Primary, It.Is<InstrumentResult>(r => r.PatientId == "PAT-1" && r.Barcode == "BAR-1" && r.TestCode == "GLU" && r.Value == "5.6" && r.Units == "mmol/L" && r.ValueType == "NM")));
        data.Setup(d => d.SaveMessage(ConsumerInstrumentIds.Primary, "127.0.0.1", raw)).Callback(() => Assert.Empty(host.Sent));
        await using var handler = new MedicalSystemMessageHandler(host, NullLogger<MedicalSystemMessageHandler>.Instance, new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data.Object);

        host.Receive(raw);
        await handler.DrainAsync().WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Contains("MSA|AA|MSG-1|", Assert.Single(host.Sent));
        data.VerifyAll();
    }

    [Fact]
    public async Task Receive_LisSaveFailure_ReturnsErrorAckAndAcceptsNextMessage()
    {
        var host = new TestHost();
        var raw = MessageFixtures.Read("medical-result.hl7");
        var data = new Mock<IInstrumentDataService>();
        data.SetupSequence(d => d.SaveResult(ConsumerInstrumentIds.Primary, It.IsAny<InstrumentResult>())).Throws(new IOException("LIS is unavailable")).Pass();
        await using var handler = new MedicalSystemMessageHandler(host, NullLogger<MedicalSystemMessageHandler>.Instance, new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data.Object);
        var errors = new List<string>(); handler.Error += (_, e) => errors.Add(e);

        host.Receive(raw); host.Receive(raw.Replace("MSG-1", "MSG-2"));
        await handler.DrainAsync().WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Single(errors);
        Assert.Contains("MSA|AE|MSG-1|", host.Sent.First());
        Assert.Contains("MSA|AA|MSG-2|", host.Sent.Last());
    }

    [Theory]
    [InlineData("AL", true, true)]
    [InlineData("SU", true, true)]
    [InlineData("ER", true, false)]
    [InlineData("NE", true, false)]
    [InlineData("SU", false, false)]
    [InlineData("ER", false, true)]
    public async Task Receive_AckPolicy_RespectsSuccessAndFailure(string policy, bool success, bool expectedAck)
    {
        var host = new TestHost();
        var data = new Mock<IInstrumentDataService>();
        if (!success) data.Setup(d => d.SaveMessage(ConsumerInstrumentIds.Primary, It.IsAny<string>(), It.IsAny<string>())).Throws(new IOException("Save failed"));
        await using var handler = new Hl7MessageHandler(host, NullLogger<Hl7MessageHandler>.Instance, new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data.Object);
        var raw = $"MSH|^~\\&|A|LAB|LIS|LAB|20230127120000||ORU^R01|MSG-1|P|2.3.1|||{policy}\r";

        host.Receive(raw);
        await handler.DrainAsync().WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Equal(expectedAck ? 1 : 0, host.Sent.Count);
    }

    [Fact]
    public async Task Receive_MedicalSystemQuery_ReturnsBarcodeAndRequestedTests()
    {
        var host = new TestHost();
        var data = new Mock<IInstrumentDataService>(MockBehavior.Strict);
        data.Setup(d => d.GetOrders(ConsumerInstrumentIds.Primary, "BAR-1")).Returns(new[] { new Order { ConsumerInstrumentId = ConsumerInstrumentIds.Primary, Barcode = "BAR-1", Analyses = new() { new Analysis("1", "GLU") } } });
        await using var handler = new MedicalSystemMessageHandler(host, NullLogger<MedicalSystemMessageHandler>.Instance, new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data.Object);

        host.Receive(MessageFixtures.Read("medical-query.hl7"));
        await handler.DrainAsync().WaitAsync(TimeSpan.FromSeconds(3));

        var response = Assert.Single(host.Sent);
        Assert.Contains("MSA|OK|QUERY-1|", response);
        Assert.Contains("DSP|2||BAR-1|", response);
        Assert.Contains("DSP|3|1|GLU\r", response);
        data.VerifyAll();
    }

    [Fact]
    public async Task Receive_MedicalSystemQueryWithoutTests_ReturnsNotFound()
    {
        var host = new TestHost();
        var data = new Mock<IInstrumentDataService>();
        data.Setup(d => d.GetOrders(ConsumerInstrumentIds.Primary, "BAR-1")).Returns(Array.Empty<Order>());
        await using var handler = new MedicalSystemMessageHandler(host, NullLogger<MedicalSystemMessageHandler>.Instance, new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data.Object);

        host.Receive(MessageFixtures.Read("medical-query.hl7"));
        await handler.DrainAsync().WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Contains("MSA|NF|QUERY-1|", Assert.Single(host.Sent));
    }

    [Fact]
    public async Task Receive_QualityControl_MapsQcFieldsWithoutCreatingPatientResult()
    {
        var host = new TestHost();
        var data = new Mock<IInstrumentDataService>();
        var header = MessageFixtures.Read("medical-result.hl7").Split('\r')[0];
        header = header[..^1] + "2";
        var fields = Enumerable.Repeat("", 24).ToArray();
        fields[0] = "OBR"; fields[2] = "QC-BAR"; fields[13] = "CONTROL"; fields[16] = "LOT";
        fields[17] = "5"; fields[18] = "0.2"; fields[19] = "5.1"; fields[20] = "mmol/L"; fields[21] = "N"; fields[23] = "1-2s";
        await using var handler = new MedicalSystemMessageHandler(host, NullLogger<MedicalSystemMessageHandler>.Instance, new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data.Object);

        host.Receive(header + "\r" + string.Join('|', fields) + "\r");
        await handler.DrainAsync().WaitAsync(TimeSpan.FromSeconds(3));

        data.Verify(d => d.SaveQualityControl(ConsumerInstrumentIds.Primary, It.Is<QualityControlResult>(r => r.Barcode == "QC-BAR" && r.LotNumber == "LOT" && r.Value == "5.1" && r.StandardDeviation == "0.2")), Times.Once);
        data.Verify(d => d.SaveResult(It.IsAny<Guid>(), It.IsAny<InstrumentResult>()), Times.Never);
        Assert.Contains("MSA|AA|", Assert.Single(host.Sent));
    }
}
