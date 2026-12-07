using System.Text.Json;
using LIM.ConnectorHost.Configuration;
using LIM.ConnectorHost.Data;
using LIM.ConnectorHost.Messaging;
using LIM.ConnectorHost.Persistence;
using LIM.SharedKernel.Serialization;
using LIM.UnitTests.Connector.TestDoubles;
using StackExchange.Redis;

namespace LIM.UnitTests.ConnectorHost;

[Trait("Category", "Unit")]
public sealed class InstrumentDataServiceTests
{
    internal static AssignmentStore Assignments(InstrumentJournal journal) => new(journal,
        new Lazy<Task<IConnectionMultiplexer>>(() => throw new InvalidOperationException("Redis must not be used by local operations.")),
        new ConnectorHostOptions { LisSourceId = "lis" });
    private static InstrumentDataService Service(InstrumentJournal journal) => new(journal, Assignments(journal));

    [Fact]
    public async Task AcceptResult_RestartRetainsPayloadAndIdempotency_ChangedContentConflicts()
    {
        using var directory = new TestDirectory();
        var result = Result();
        using (var journal = new InstrumentJournal(directory.File("journal")))
        {
            Assert.Equal(AcceptanceStatus.Accepted, await Service(journal).AcceptResultAsync(result));
            Assert.Equal(AcceptanceStatus.AlreadyAccepted, await Service(journal).AcceptResultAsync(result));
        }
        using var reopened = new InstrumentJournal(directory.File("journal"));
        Assert.Equal(AcceptanceStatus.AlreadyAccepted, await Service(reopened).AcceptResultAsync(result));
        result.Value!.RawValue = "changed";
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(reopened).AcceptResultAsync(result));
        var stored = Assert.Single(await reopened.ReadAsync(nameof(ReceivedTestResult))).Data.Deserialize<ReceivedTestResult>(LimJson.Options)!;
        Assert.Equal("5.60", stored.Value!.RawValue);
        Assert.Equal("GLU", stored.InstrumentTestCode);
        Assert.Equal("BAR", stored.Barcode);
    }

    [Fact]
    public async Task SaveMessage_SameLogicalIdentityInNewSession_PreservesFirstAcquisition()
    {
        using var directory = new TestDirectory();
        using var journal = new InstrumentJournal(directory.File("journal"));
        var service = Service(journal);
        var context = Context();
        var message = new ReceivedInstrumentMessage { Id = context.Id, Context = context, RawMessage = "frame1", LogicalMessage = "H...L" };
        Assert.Equal(AcceptanceStatus.Accepted, await service.SaveMessageAsync(message));
        message.Context = context with { SessionId = Guid.NewGuid(), ReceivedAt = context.ReceivedAt.AddMinutes(1), RemoteAddress = "other" };
        message.RawMessage = "reframed";
        Assert.Equal(AcceptanceStatus.AlreadyAccepted, await service.SaveMessageAsync(message));
        var stored = Assert.Single(await journal.ReadAsync(nameof(ReceivedInstrumentMessage))).Data.Deserialize<ReceivedInstrumentMessage>(LimJson.Options)!;
        Assert.Equal(context.SessionId, stored.Context.SessionId);
        Assert.Equal("frame1", stored.RawMessage);
        message.LogicalMessage = "different";
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveMessageAsync(message));
    }

    [Fact]
    public async Task AcceptResultQcAndRaw_SameId_HaveSeparateJournalKindsAndPreserveBytes()
    {
        using var directory = new TestDirectory();
        using var journal = new InstrumentJournal(directory.File("journal"));
        var service = Service(journal);
        var result = Result();
        await service.AcceptResultAsync(result);
        await service.AcceptQualityControlAsync(new ReceivedQualityControlResult
        {
            Id = result.Id, ConsumerInstrumentId = result.ConsumerInstrumentId, LotNumber = "LOT", TargetMeanRaw = "2.20",
            Value = new ResultValueData { RawValue = "2.25" }
        });
        var raw = new RawInstrumentData
        {
            Id = result.Id, ConsumerInstrumentId = result.ConsumerInstrumentId, SessionId = Guid.NewGuid(),
            Profile = InstrumentProfile.Miura, IsWriteAttempt = true, Direction = DataDirection.Sent,
            Payload = new byte[] { 0, 2, 3, 13, 255 }, CapturedAt = DateTimeOffset.UtcNow, SequenceNumber = 1
        };
        await service.CaptureRawAsync(raw);
        Assert.Equal(3, (await journal.ReadAsync()).Count);
        var stored = Assert.Single(await journal.ReadAsync(nameof(RawInstrumentData))).Data.Deserialize<RawInstrumentData>(LimJson.Options)!;
        Assert.Equal(raw.Payload, stored.Payload);
        Assert.True(stored.IsWriteAttempt);
        Assert.Equal(InstrumentProfile.Miura, stored.Profile);
    }

    [Fact]
    public async Task ExportCompletion_IsScopedToInstrumentAndSurvivesRestart()
    {
        using var directory = new TestDirectory();
        var first = Export(ConsumerInstrumentIds.Primary);
        var other = Export(ConsumerInstrumentIds.Secondary);
        using (var journal = new InstrumentJournal(directory.File("journal")))
        {
            var handler = new ExportResultHandler(journal);
            await handler.Handle(first); await handler.Handle(first); await handler.Handle(other);
            var service = Service(journal);
            Assert.Equal(first.Id, Assert.Single(await service.GetExportResultsAsync(first.ConsumerInstrumentId)).Id);
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.CompleteExportAsync(first.ConsumerInstrumentId, new[] { other.Id }));
            await service.CompleteExportAsync(first.ConsumerInstrumentId, new[] { first.Id, first.Id });
            await service.CompleteExportAsync(first.ConsumerInstrumentId, new[] { first.Id });
            Assert.Single(await journal.ReadAsync(nameof(ExportDeliveryCompleted)));
        }
        using var reopened = new InstrumentJournal(directory.File("journal"));
        Assert.Empty(await Service(reopened).GetExportResultsAsync(first.ConsumerInstrumentId));
        Assert.Equal(other.Id, Assert.Single(await Service(reopened).GetExportResultsAsync(other.ConsumerInstrumentId)).Id);
        Assert.Single(await reopened.ReadAsync(nameof(ExportDeliveryCompleted), pendingOnly: true));
    }

    [Fact]
    public async Task Journal_SentMarkerAndRequeue_ArePersistent()
    {
        using var directory = new TestDirectory();
        var result = Result();
        using (var journal = new InstrumentJournal(directory.File("journal")))
        {
            await Service(journal).AcceptResultAsync(result);
            await journal.MarkSentAsync(Assert.Single(await journal.ReadAsync()));
        }
        using var reopened = new InstrumentJournal(directory.File("journal"));
        Assert.Empty(await reopened.ReadAsync(pendingOnly: true));
        await reopened.RequeueAsync(nameof(ReceivedTestResult), result.Id, default);
        Assert.Single(await reopened.ReadAsync(pendingOnly: true));
    }

    [Fact]
    public async Task Journal_CorruptPayload_FailsClosedOnRestart()
    {
        using var directory = new TestDirectory();
        var path = directory.File("journal");
        using (var journal = new InstrumentJournal(path)) await Service(journal).AcceptResultAsync(Result());
        var file = Assert.Single(Directory.GetFiles(path, "*.json"));
        await File.WriteAllTextAsync(file, (await File.ReadAllTextAsync(file)).Replace("5.60", "6.70"));
        Assert.Throws<IOException>(() => new InstrumentJournal(path));
    }

    internal static InstrumentMessageContext Context() => new()
    {
        Id = Guid.NewGuid(), ConsumerInstrumentId = ConsumerInstrumentIds.Primary, SessionId = Guid.NewGuid(),
        Format = "HL7", Profile = InstrumentProfile.MedicalSystem, ReceivedAt = DateTimeOffset.UtcNow, RemoteAddress = "127.0.0.1"
    };
    private static ReceivedTestResult Result() => new()
    {
        Id = Guid.NewGuid(), ConsumerInstrumentId = ConsumerInstrumentIds.Primary, Barcode = "BAR", Context = Context(),
        InstrumentTestCode = "GLU", Value = new ResultValueData { RawValue = "5.60", Unit = "mmol/L" }, ReceivedAt = DateTimeOffset.UtcNow
    };
    private static ExportResultData Export(Guid instrument) => new()
    {
        Id = Guid.NewGuid(), ConsumerInstrumentId = instrument, Barcode = "BAR", InstrumentTestCode = "GLU",
        Value = new ResultValueData { RawValue = "5.60" }
    };
}
