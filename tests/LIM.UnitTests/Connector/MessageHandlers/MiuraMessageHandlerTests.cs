using LIM.Connector.Abstraction;
using LIM.Connector.Behavior.MessageHandler;
using LIM.Connector.Configuration;
using LIM.Connector.Models;
using LIM.UnitTests.Connector.TestDoubles;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace LIM.UnitTests.Connector.MessageHandlers;

[Trait("Category", "Unit")]
public sealed class MiuraMessageHandlerTests
{
    private static MiuraMessageHandler Create(TestHost host, IInstrumentDataService data, MiuraOptions? options = null)
        => new(host, NullLogger<MiuraMessageHandler>.Instance, new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data, options: options);
    private static string Query(string sample = "BAR", string test = "ALL", string status = "O")
        => $"H|\\^&|||MIURA|||||||P||\rQ|1|{sample}||{test}||||||||{status}\rL|1|N\r";
    private static OrderQueryResult Order() => TestAssignments.Create(ConsumerInstrumentIds.Primary,
        "BAR", BiomaterialType.Plasma, Sex.Female, ("1", "f7"), ("2", "f1"));
    private static string Result(string value = "2.247595", string test = "^^^f7", string status = "F", string termination = "N", string action = "N")
        => "H|\\^&|||MIURA|||||||P||\rP|1|\rO|1|BAR||^^^f7|R||||||" + action + "||||S|||F|||||||F|||||\r"
            + $"R|1|{test}|{value}|mg/l|1.2:5.3|N||{status}||admin|||Miura\rC|1|I|BOR||\rL|1|{termination}\r";

    [Fact]
    public async Task Receive_SpecificSampleAndTest_FiltersCommonOrdersAndUsesConfiguredTypes()
    {
        var host = new TestHost(); var data = new Mock<IInstrumentDataService>();
        data.Setup(service => service.GetOrdersAsync(ConsumerInstrumentIds.Primary, "BAR", It.IsAny<CancellationToken>())).ReturnsAsync(TestAssignments.Combine(new[] { Order() }));
        var options = new MiuraOptions(); options.SampleTypes[BiomaterialType.Plasma] = 'P'; options.PatientTypes[Sex.Female] = 'W';
        await using var handler = Create(host, data.Object, options);
        options.SampleTypes[BiomaterialType.Plasma] = 'X';
        host.Receive(Query(test: "^^^f1")); await handler.DrainAsync(); Assert.Empty(host.Sent);
        host.Complete(); await handler.DrainAsync();
        var order = Assert.Single(host.Sent, record => record.StartsWith("O|")).Split('|');
        Assert.Equal("BAR", order[2]); Assert.Empty(order[3]); Assert.Equal("^^^f1", order[4]);
        Assert.Equal("A", order[11]); Assert.Equal("P", order[15]); Assert.Equal("W", order[18]);
        data.Verify(service => service.GetOrdersAsync(ConsumerInstrumentIds.Primary, "BAR", It.IsAny<CancellationToken>()), Times.Once);
        data.Verify(service => service.CompleteExportAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Receive_NoMatchingTest_ReturnsNoInformationWithoutInventingOrder()
    {
        var host = new TestHost(); var data = new Mock<IInstrumentDataService>();
        data.Setup(service => service.GetOrdersAsync(ConsumerInstrumentIds.Primary, "BAR", It.IsAny<CancellationToken>())).ReturnsAsync(TestAssignments.Combine(new[] { Order() }));
        await using var handler = Create(host, data.Object);
        host.Receive(Query(test: "^^^b9")); host.Complete(); await handler.DrainAsync();
        Assert.Equal(2, host.Sent.Count); Assert.Equal("L|1|I\r", host.Sent.Last());
    }

    [Theory]
    [InlineData("O", "f7")]
    [InlineData("O", "^f7^^1")]
    [InlineData("O", "^^^GLU")]
    [InlineData("F", "ALL")]
    [InlineData("", "ALL")]
    public async Task Receive_InvalidQuery_ReportsErrorWithoutRequestingDal(string status, string code)
    {
        var host = new TestHost(); var data = new Mock<IInstrumentDataService>();
        await using var handler = Create(host, data.Object); var errors = new List<string>(); handler.Error += (_, error) => errors.Add(error);
        host.Receive(Query(test: code, status: status)); host.Complete(); await handler.DrainAsync();
        Assert.NotEmpty(errors); Assert.Empty(host.Sent);
        data.Verify(service => service.GetOrdersAsync(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("GLU")]
    [InlineData("f|")]
    [InlineData("f")]
    public async Task Receive_InvalidDalMethodCode_DoesNotStartPartialResponse(string code)
    {
        var host = new TestHost(); var data = new Mock<IInstrumentDataService>(); var order = TestAssignments.Create(ConsumerInstrumentIds.Primary, "BAR", BiomaterialType.Serum, Sex.Female, ("", "f7"), ("", code));
        data.Setup(service => service.GetOrdersAsync(ConsumerInstrumentIds.Primary, "BAR", It.IsAny<CancellationToken>())).ReturnsAsync(TestAssignments.Combine(new[] { order }));
        await using var handler = Create(host, data.Object); var errors = new List<string>(); handler.Error += (_, error) => errors.Add(error);
        host.Receive(Query()); host.Complete(); await handler.DrainAsync();
        Assert.NotEmpty(errors); Assert.Empty(host.Sent);
    }

    [Theory]
    [InlineData("bad-number", "^^^f7", "F", "N")]
    [InlineData("NaN", "^^^f7", "F", "N")]
    [InlineData("Infinity", "^^^f7", "F", "N")]
    [InlineData("1e309", "^^^f7", "F", "N")]
    [InlineData("1.1", "^f7^^1", "F", "N")]
    [InlineData("1.1", "^^^f7", "X", "N")]
    [InlineData("1.1", "^^^f7", "F", "T")]
    [InlineData("1.1", "^^^f7", "F", "E")]
    [InlineData("1.1", "^^^f7", "F", "I")]
    public async Task Receive_InvalidResult_RetainsRawAndReportsErrorWithoutSavingNumericResult(string value, string test, string status, string termination)
    {
        var host = new TestHost(); var data = new Mock<IInstrumentDataService>();
        await using var handler = Create(host, data.Object); var errors = new List<string>(); handler.Error += (_, error) => errors.Add(error);
        host.Receive(Result(value, test, status, termination)); await handler.DrainAsync();
        Assert.NotEmpty(errors);
        data.Verify(service => service.AcceptResultAsync(It.IsAny<IReceivedTestResult>(), It.IsAny<CancellationToken>()), Times.Never);
        data.Verify(service => service.SaveMessageAsync(It.Is<IReceivedInstrumentMessage>(item => (item.Context.ConsumerInstrumentId == ConsumerInstrumentIds.Primary) && (item.Context.RemoteAddress == "127.0.0.1")), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Receive_QualityControlAction_DoesNotApplyControlAsPatientResult()
    {
        var host = new TestHost(); var data = new Mock<IInstrumentDataService>();
        await using var handler = Create(host, data.Object);
        host.Receive(Result(action: "Q")); await handler.DrainAsync();
        data.Verify(service => service.AcceptQualityControlAsync(It.Is<IReceivedQualityControlResult>(item => item.ConsumerInstrumentId == ConsumerInstrumentIds.Primary && (item.InstrumentTestCode == "f7" && item.Barcode == "BAR" && item.Details!.PatientType == "F"
            && item.Details.Comments.Count == 1)), It.IsAny<CancellationToken>()), Times.Once);
        data.Verify(service => service.AcceptResultAsync(It.IsAny<IReceivedTestResult>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("1e30")]
    [InlineData("1.100000")]
    public async Task Receive_FiniteFloatingPointResult_PreservesOriginalNumericText(string value)
    {
        var host = new TestHost(); var data = new Mock<IInstrumentDataService>();
        await using var handler = Create(host, data.Object);
        host.Receive(Result(value)); await handler.DrainAsync();
        data.Verify(service => service.AcceptResultAsync(It.Is<IReceivedTestResult>(item => item.ConsumerInstrumentId == ConsumerInstrumentIds.Primary && (item.Value!.RawValue == value)), It.IsAny<CancellationToken>()), Times.Once);
    }
}
