using System.Text.Json;
using LIM.ConnectorHost.Data;
using LIM.ConnectorHost.Persistence;
using LIM.SharedKernel.Serialization;
using LIM.UnitTests.Connector.TestDoubles;

namespace LIM.UnitTests.ConnectorHost;

[Trait("Category", "Unit")]
public sealed class AssignmentStoreTests
{
    [Fact]
    public async Task CompletedOrder_IsNotReturnedAndLateActiveVersionCannotReviveIt()
    {
        using var directory = new TestDirectory();
        using var journal = new InstrumentJournal(directory.File("journal"));
        var store = InstrumentDataServiceTests.Assignments(journal);
        var fixture = TestAssignments.Create(ConsumerInstrumentIds.Primary, "BAR", tests: new[] { ("1", "GLU") });
        var original = Change(fixture.Orders[0]);
        var request = await Request(store, journal);
        await store.ApplyAsync(new AssignmentSnapshot
        {
            SourceId = "lis", ConsumerInstrumentId = ConsumerInstrumentIds.Primary, RequestId = request.Id,
            Orders = new[] { original }, TestMappings = fixture.TestMappings
        });
        await store.ApplyAsync(new OrderChanged { Id = Guid.NewGuid(), SourceId = "lis", Order = original.Order, Version = 2, IsCompleted = true });
        await store.ApplyAsync(original);
        Assert.Empty((await store.ReadAsync(ConsumerInstrumentIds.Primary, "BAR", default)).Orders);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.ApplyAsync(Change(original.Order, 2)));
    }
    [Fact]
    public async Task Read_BeforeFullSnapshot_IsNotReady_ThenFiltersExactBarcodeAndCancelledOrders()
    {
        using var directory = new TestDirectory();
        using var journal = new InstrumentJournal(directory.File("journal"));
        var store = InstrumentDataServiceTests.Assignments(journal);
        var fixture = TestAssignments.Create(ConsumerInstrumentIds.Primary, "000123", tests: new[] { ("1", "GLU") });
        var other = TestAssignments.Create(ConsumerInstrumentIds.Primary, "123", tests: new[] { ("2", "ALT") });
        var first = Change(fixture.Orders[0]);
        await store.ApplyAsync(first);
        Assert.False((await store.ReadAsync(ConsumerInstrumentIds.Primary, null, default)).IsReady);
        var request = await Request(store, journal);
        await store.ApplyAsync(new AssignmentSnapshot
        {
            SourceId = "lis", ConsumerInstrumentId = ConsumerInstrumentIds.Primary, RequestId = request.Id,
            Orders = new[] { first, Change(other.Orders[0], cancelled: true) }, TestMappings = fixture.TestMappings.Concat(other.TestMappings).ToArray()
        });

        var result = await store.ReadAsync(ConsumerInstrumentIds.Primary, "000123", default);
        Assert.True(result.IsReady);
        Assert.Equal(first.Order.Id, Assert.Single(result.Orders).Id);
        Assert.Empty((await store.ReadAsync(ConsumerInstrumentIds.Primary, "123", default)).Orders);
        Assert.Empty((await store.ReadAsync(ConsumerInstrumentIds.Secondary, null, default)).Orders);
        Assert.Equal(fixture.TestMappings[0].TestId, result.TestMappings[0].TestId);
    }

    [Fact]
    public async Task Snapshot_DelayedResponse_DoesNotUndoNewCancellation_AndStateSurvivesRestart()
    {
        using var directory = new TestDirectory();
        var fixture = TestAssignments.Create(ConsumerInstrumentIds.Primary, "BAR", tests: new[] { ("1", "GLU") });
        using (var journal = new InstrumentJournal(directory.File("journal")))
        {
            var store = InstrumentDataServiceTests.Assignments(journal);
            var first = Change(fixture.Orders[0]);
            await store.ApplyAsync(first);
            var request = await Request(store, journal);
            await store.ApplyAsync(Change(first.Order, 2, true));
            await store.ApplyAsync(new AssignmentSnapshot
            {
                SourceId = "lis", ConsumerInstrumentId = ConsumerInstrumentIds.Primary, RequestId = request.Id,
                Orders = new[] { first }, TestMappings = fixture.TestMappings
            });
            await store.ApplyAsync(first); // Late version 1 cannot revive the order.
            Assert.Empty((await store.ReadAsync(ConsumerInstrumentIds.Primary, null, default)).Orders);
            await Assert.ThrowsAsync<InvalidOperationException>(() => store.ApplyAsync(Change(first.Order, 2, false)));
        }
        using var reopened = new InstrumentJournal(directory.File("journal"));
        var restored = await InstrumentDataServiceTests.Assignments(reopened).ReadAsync(ConsumerInstrumentIds.Primary, null, default);
        Assert.True(restored.IsReady);
        Assert.Empty(restored.Orders);
        Assert.Single(restored.TestMappings);
    }

    [Fact]
    public async Task Snapshot_UnsolicitedOrWrongSource_DoesNotMakeCacheReady()
    {
        using var directory = new TestDirectory();
        using var journal = new InstrumentJournal(directory.File("journal"));
        var store = InstrumentDataServiceTests.Assignments(journal);
        var snapshot = new AssignmentSnapshot
        {
            SourceId = "lis", ConsumerInstrumentId = ConsumerInstrumentIds.Primary, RequestId = Guid.NewGuid(),
            Orders = Array.Empty<OrderChanged>(), TestMappings = Array.Empty<InstrumentTestMappingData>()
        };
        await store.ApplyAsync(snapshot);
        Assert.False((await store.ReadAsync(ConsumerInstrumentIds.Primary, null, default)).IsReady);
        snapshot.SourceId = "foreign-lis";
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.ApplyAsync(snapshot));
    }

    [Fact]
    public async Task Request_RetryReusesIdentityAndRequeuesPreviouslySentRequest()
    {
        using var directory = new TestDirectory();
        using var journal = new InstrumentJournal(directory.File("journal"));
        var store = InstrumentDataServiceTests.Assignments(journal);
        var first = await Request(store, journal);
        await journal.MarkSentAsync(Assert.Single(await journal.ReadAsync(nameof(AssignmentSnapshotRequested))));
        var state = (await journal.LoadStateAsync<AssignmentState>(ConsumerInstrumentIds.Primary))!;
        await journal.SaveStateAsync(ConsumerInstrumentIds.Primary, state with { SnapshotRequestedAt = DateTimeOffset.UtcNow.AddMinutes(-1) });
        // A fresh store reads the persisted retry state; no wall-clock sleep is needed.
        store = InstrumentDataServiceTests.Assignments(journal);
        await store.RequestAsync(ConsumerInstrumentIds.Primary, "host-queue", default);
        var pending = Assert.Single(await journal.ReadAsync(nameof(AssignmentSnapshotRequested), pendingOnly: true));
        Assert.Equal(first.Id, pending.Id);
    }

    private static async Task<AssignmentSnapshotRequested> Request(AssignmentStore store, InstrumentJournal journal)
    {
        await store.RequestAsync(ConsumerInstrumentIds.Primary, "host-queue", default);
        return Assert.Single(await journal.ReadAsync(nameof(AssignmentSnapshotRequested))).Data.Deserialize<AssignmentSnapshotRequested>(LimJson.Options)!;
    }
    private static OrderChanged Change(OrderData order, int version = 1, bool cancelled = false) => new()
    {
        Id = Guid.NewGuid(), SourceId = "lis", Order = order, Version = version, IsCancelled = cancelled, ChangedAt = DateTimeOffset.UtcNow
    };
}
