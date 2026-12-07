using System.Text;
using System.Text.Json;
using LIM.SharedKernel.Messages;
using LIM.SharedKernel.Rebus;
using LIM.SharedKernel.Serialization;
using Rebus.Activation;
using Rebus.Config;
using Rebus.Messages;
using Rebus.Persistence.InMem;
using Rebus.Serialization;
using Rebus.Serialization.Json;
using Rebus.Transport.InMem;

namespace LIM.UnitTests.Serialization;

[Trait("Category", "Unit")]
public sealed class RebusJsonTests
{
    [Fact]
    public async Task LegacyShortNameAndPascalCase_ReadConfigurationWithoutTypeMetadata()
    {
        using var harness = new SerializerHarness();
        var transport = LegacyMessage("legacy-apply-configuration.json", nameof(ApplyConnectorConfiguration));
        var message = await harness.Serializer.Deserialize(transport);
        var command = Assert.IsType<ApplyConnectorConfiguration>(message.Body);
        Assert.IsType<ConnectorConfigurationData>(command.Configuration);
        Assert.Equal("MIURA", command.Configuration.AnalyzerName);
        Assert.Equal(TimeSpan.FromSeconds(90), command.Configuration.ExportInterval);
        Assert.Equal(TimeSpan.FromHours(3), command.SentAt.Offset);
    }

    [Fact]
    public async Task LegacyReport_RestoresConcreteStatusesAndNullFields()
    {
        using var harness = new SerializerHarness();
        var transport = LegacyMessage("legacy-host-status.json", nameof(HostStatusReport));
        var report = Assert.IsType<HostStatusReport>((await harness.Serializer.Deserialize(transport)).Body);
        var instrument = Assert.Single(report.Instruments);
        Assert.IsType<InstrumentStatusData>(instrument);
        Assert.Null(instrument.LastError);
        Assert.Equal(TimeSpan.FromHours(3), instrument.LastHeartbeat!.Value.Offset);
    }

    [Fact]
    public async Task PreviousLisAdapterTypeNamesAndJson_AreStillReadable()
    {
        using var previous = new SerializerHarness(legacy: true);
        using var current = new SerializerHarness();
        var order = LisAdapter.OrderValidationTests.ValidRequest().Order;
        var changed = new OrderChanged { Id = Guid.NewGuid(), SourceId = "lis", Order = order };
        var oldTransport = await previous.Serializer.Serialize(new Message(new(), changed));
        Assert.NotEqual(nameof(OrderChanged), oldTransport.Headers[Headers.Type]);
        var restored = Assert.IsType<OrderChanged>((await current.Serializer.Deserialize(oldTransport)).Body);
        Assert.Equal(changed.Id, restored.Id);
        Assert.Equal(order.Tests[0].TestId, restored.Order.Tests[0].TestId);
    }

    [Fact]
    public async Task ResultsQcAndRaw_RoundTripWithSharedSerialization()
    {
        using var harness = new SerializerHarness();
        var result = new ReceivedTestResult
        {
            Id = Guid.NewGuid(), Value = new ResultValueData { RawValue = "<0.1" },
            AdditionalData = new() { ["instrumentExtension"] = JsonSerializer.SerializeToElement(new { lot = "L1" }) }
        };
        var restored = await RoundTrip(harness, result);
        Assert.Equal("<0.1", restored.Value!.RawValue);
        Assert.Equal("L1", restored.AdditionalData!["instrumentExtension"].GetProperty("lot").GetString());
        var qc = await RoundTrip(harness, new ReceivedQualityControlResult { LotNumber = "QC-LOT", TargetMean = 5.25m });
        Assert.Equal("QC-LOT", qc.LotNumber);
        Assert.Equal(5.25m, qc.TargetMean);
        var bytes = Enumerable.Range(0, 256).Select(value => (byte)value).ToArray();
        var raw = await RoundTrip(harness, new RawInstrumentData { Payload = bytes });
        Assert.Equal(bytes, raw.Payload);
    }

    [Fact]
    public void SharedSettings_PreserveExistingLisAdapterFingerprintInput()
    {
        var request = LisAdapter.OrderValidationTests.ValidRequest();
        var previous = JsonSerializer.Serialize(request, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal(previous, JsonSerializer.Serialize(request, LimJson.Options));
    }

    [Fact]
    public async Task LegacyTopicPublication_ReachesNewSubscription()
    {
        var network = new InMemNetwork();
        var subscriptions = new InMemorySubscriberStore();
        using var sender = new BuiltinHandlerActivator();
        using var receiver = new BuiltinHandlerActivator();
        var received = new TaskCompletionSource<HostStatusReport>(TaskCreationOptions.RunContinuationsAsynchronously);
        receiver.Handle<HostStatusReport>(message => { received.TrySetResult(message); return Task.CompletedTask; });
        var oldBus = Configure.With(sender).Transport(t => t.UseInMemoryTransport(network, "old-publisher"))
            .Subscriptions(s => s.StoreInMemory(subscriptions))
            .Serialization(s => s.UseSystemJson(LimJson.Options)).Start();
        var newBus = Configure.With(receiver).Transport(t => t.UseInMemoryTransport(network, "new-receiver"))
            .Subscriptions(s => s.StoreInMemory(subscriptions))
            .Serialization(LimRebusSerialization.Configure).Options(LimRebusSerialization.ConfigureTopics).Start();
        await LimRebusSerialization.SubscribeAsync(newBus, typeof(HostStatusReport));
        await oldBus.Publish(new HostStatusReport { HostId = "host", Instruments = Array.Empty<InstrumentStatusData>() });
        Assert.Equal("host", (await received.Task.WaitAsync(TimeSpan.FromSeconds(10))).HostId);
    }

    private static async Task<T> RoundTrip<T>(SerializerHarness harness, T value) where T : class
    {
        var transport = await harness.Serializer.Serialize(new Message(new(), value));
        Assert.Equal(typeof(T).Name, transport.Headers[Headers.Type]);
        Assert.DoesNotContain("$type", Encoding.UTF8.GetString(transport.Body));
        return Assert.IsType<T>((await harness.Serializer.Deserialize(transport)).Body);
    }

    private static TransportMessage LegacyMessage(string fileName, string typeName) => new(
        new Dictionary<string, string> { [Headers.Type] = typeName, [Headers.ContentType] = "application/json;charset=utf-8" },
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Serialization", fileName)));

    private sealed class SerializerHarness : IDisposable
    {
        private readonly BuiltinHandlerActivator _activator = new();
        public ISerializer Serializer { get; private set; } = null!;
        public SerializerHarness(bool legacy = false)
        {
            Configure.With(_activator).Transport(t => t.UseInMemoryTransport(new InMemNetwork(), "serializer"))
                .Serialization(s =>
                {
                    if (legacy) s.UseSystemJson(LimJson.Options);
                    else LimRebusSerialization.Configure(s);
                })
                .Options(o =>
                {
                    o.SetNumberOfWorkers(0);
                    o.Decorate<ISerializer>(c => Serializer = c.Get<ISerializer>());
                }).Start();
        }
        public void Dispose() => _activator.Dispose();
    }
}
