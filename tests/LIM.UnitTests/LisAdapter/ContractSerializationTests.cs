using System.Text.Json;
using LIM.LisAdapter.Application;
using LIM.LisAdapter.Messaging;
using LIM.SharedKernel.Contracts;
using LIM.SharedKernel.Messages;
using Rebus.Activation;
using Rebus.Config;
using Rebus.Messages;
using Rebus.Serialization.Json;
using Rebus.Transport.InMem;

namespace LIM.UnitTests.LisAdapter;

[Trait("Category", "Unit")]
public sealed class ContractSerializationTests
{
    [Fact]
    public void Order_RoundTrip_PreservesInterfacesAndAssignmentIds()
    {
        var order = OrderValidationTests.ValidRequest().Order;
        var restored = JsonSerializer.Deserialize<OrderData>(JsonSerializer.Serialize(order, JsonDefaults.Options), JsonDefaults.Options)!;
        IOrder contract = restored;
        Assert.Equal(order.Tests[0].Id, contract.Tests[0].Id);
        Assert.Equal("000123", contract.Specimen.Barcode);
        Assert.Null(contract.PatientContext.Age);
        Assert.Equal(order.Specimen.CollectedAt, restored.Specimen.CollectedAt);
    }

    [Theory]
    [InlineData("2026-01-15T10:30:00Z")]
    [InlineData("2026-01-15T10:30:00+03:00")]
    public void Specimen_CollectionTimeWithOffset_RoundTrips(string time)
    {
        var specimen = JsonSerializer.Deserialize<SpecimenData>($$"""{"barcode":"000123","biomaterialType":1,"collectedAt":"{{time}}"}""", JsonDefaults.Options)!;
        Assert.Equal(DateTimeOffset.Parse(time), specimen.CollectedAt);
        var copy = JsonSerializer.Deserialize<SpecimenData>(JsonSerializer.Serialize(specimen, JsonDefaults.Options), JsonDefaults.Options)!;
        Assert.Equal(specimen.CollectedAt, copy.CollectedAt);
        Assert.Equal(specimen.CollectedAt!.Value.Offset, copy.CollectedAt!.Value.Offset);
    }

    [Theory]
    [InlineData("2026-01-15T10:30:00")]
    [InlineData("2026-01-15")]
    public void Specimen_CollectionTimeWithoutOffset_IsRejected(string time)
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<SpecimenData>($$"""{"barcode":"000123","collectedAt":"{{time}}"}""", JsonDefaults.Options));
    }

    [Fact]
    public async Task Rebus_Result_RoundTrip_PreservesUnknownMetadataAndMissingBusinessFields()
    {
        using var activator = new BuiltinHandlerActivator();
        var received = new TaskCompletionSource<ReceivedTestResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        activator.Handle<ReceivedTestResult>(message => { received.TrySetResult(message); return Task.CompletedTask; });
        var network = new InMemNetwork();
        var bus = Configure.With(activator).Transport(t => t.UseInMemoryTransport(network, "results"))
            .Serialization(s => s.UseSystemJson(JsonDefaults.Options)).Start();
        var message = new ReceivedTestResult
        {
            Id = Guid.NewGuid(), ConsumerInstrumentId = Guid.NewGuid(),
            Value = new ResultValueData { RawValue = "<0.1" },
            AdditionalData = new() { ["dilution"] = JsonSerializer.SerializeToElement("1:10") }
        };
        await bus.Advanced.Routing.Send("results", message);
        var result = await received.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Null(result.Barcode);
        Assert.Null(result.InstrumentTestCode);
        Assert.Null(result.MeasuredAt);
        Assert.Equal("<0.1", result.Value!.RawValue);
        Assert.Null(result.Value.NumericValue);
        Assert.Equal("1:10", result.AdditionalData!["dilution"].GetString());
    }

    [Fact]
    public async Task Rebus_RawData_RoundTrip_PreservesEveryByte()
    {
        using var activator = new BuiltinHandlerActivator();
        var received = new TaskCompletionSource<RawInstrumentData>(TaskCreationOptions.RunContinuationsAsynchronously);
        activator.Handle<RawInstrumentData>(message => { received.TrySetResult(message); return Task.CompletedTask; });
        var bus = Configure.With(activator).Transport(t => t.UseInMemoryTransport(new InMemNetwork(), "raw"))
            .Serialization(s => s.UseSystemJson(JsonDefaults.Options)).Start();
        var payload = Enumerable.Range(0, 256).Select(x => (byte)x).ToArray();
        await bus.Advanced.Routing.Send("raw", new RawInstrumentData { Id = Guid.NewGuid(), Payload = payload });
        var result = await received.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(payload, ((IRawInstrumentData)result).Payload.ToArray());
    }

    [Fact]
    public void ArchiveKey_DistinguishesConflictingPayloadsWithSameTransportId()
    {
        var headers = new Dictionary<string, string> { [Headers.MessageId] = "same-id" };
        var first = IncomingArchiveStep.GetKey(new TransportMessage(headers, new byte[] { 1 }));
        var second = IncomingArchiveStep.GetKey(new TransportMessage(headers, new byte[] { 2 }));
        Assert.NotEqual(first, second);
        Assert.Equal(first, IncomingArchiveStep.GetKey(new TransportMessage(headers, new byte[] { 1 })));
    }
}
