using LIM.Connector.Behavior.MessageHandler;
using LIM.Connector.Configuration;
using LIM.UnitTests.Connector.TestDoubles;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace LIM.UnitTests.Connector.MessageHandlers;

[Trait("Category", "Unit")]
public sealed class ContractBoundaryTests
{
    [Theory]
    [InlineData("not-ready")]
    [InlineData("missing-mapping")]
    [InlineData("other-instrument")]
    [InlineData("other-barcode")]
    public async Task Query_InvalidAssignmentResponse_ReportsErrorWithoutPartialWorkList(string problem)
    {
        var host = new TestHost();
        var snapshot = TestAssignments.Create(ConsumerInstrumentIds.Primary, "BAR-1", tests: new[] { ("1", "GLU") });
        snapshot = problem switch
        {
            "not-ready" => snapshot with { IsReady = false },
            "missing-mapping" => snapshot with { TestMappings = Array.Empty<InstrumentTestMappingData>() },
            "other-instrument" => TestAssignments.Create(ConsumerInstrumentIds.Secondary, "BAR-1", tests: new[] { ("1", "GLU") }),
            _ => TestAssignments.Create(ConsumerInstrumentIds.Primary, "BAR-2", tests: new[] { ("1", "GLU") })
        };
        var data = new Mock<IInstrumentDataService>();
        data.Setup(service => service.GetOrdersAsync(ConsumerInstrumentIds.Primary, "BAR-1", It.IsAny<CancellationToken>())).ReturnsAsync(snapshot);
        await using var handler = new MedicalSystemMessageHandler(host, NullLogger<MedicalSystemMessageHandler>.Instance,
            new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data.Object);
        var errors = new List<string>();
        handler.Error += (_, error) => errors.Add(error);

        host.Receive(MessageFixtures.Read("medical-query.hl7"));
        await handler.DrainAsync().WaitAsync(TimeSpan.FromSeconds(3));

        Assert.NotEmpty(errors);
        Assert.DoesNotContain(host.Sent, message => message.Contains("DSP|"));
        data.VerifyAll();
    }

    [Fact]
    public async Task Receive_ResultAcceptancePending_DoesNotSendSuccessAckUntilDurableSaveCompletes()
    {
        var host = new TestHost();
        var entered = new TaskCompletionSource<IReceivedTestResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var saved = new TaskCompletionSource<AcceptanceStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        var data = new Mock<IInstrumentDataService>(MockBehavior.Strict);
        IReceivedInstrumentMessage? logical = null;
        data.Setup(service => service.SaveMessageAsync(It.IsAny<IReceivedInstrumentMessage>(), It.IsAny<CancellationToken>()))
            .Callback<IReceivedInstrumentMessage, CancellationToken>((message, _) => logical = message).ReturnsAsync(AcceptanceStatus.Accepted);
        data.Setup(service => service.AcceptResultAsync(It.IsAny<IReceivedTestResult>(), It.IsAny<CancellationToken>()))
            .Callback<IReceivedTestResult, CancellationToken>((result, _) => entered.TrySetResult(result)).Returns(saved.Task);
        await using var handler = new MedicalSystemMessageHandler(host, NullLogger<MedicalSystemMessageHandler>.Instance,
            new InstrumentOptions { ConsumerInstrumentId = ConsumerInstrumentIds.Primary }, data.Object);
        try
        {
            host.Receive(MessageFixtures.Read("medical-result.hl7"));
            var result = await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Empty(host.Sent);
            Assert.NotEqual(Guid.Empty, result.Id);
            Assert.NotNull(logical);
            Assert.Equal(logical.Id, result.SourceMessageId);
            Assert.Equal(logical.Context.Id, result.Context!.Id);
            Assert.Equal("5.6", result.Value!.RawValue);
            saved.TrySetResult(AcceptanceStatus.Accepted);
            await handler.DrainAsync().WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Contains("MSA|AA|MSG-1|", Assert.Single(host.Sent));
            data.VerifyAll();
        }
        finally { saved.TrySetResult(AcceptanceStatus.Accepted); }
    }
}
