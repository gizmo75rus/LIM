using System.Text.Json;
using LIM.SharedKernel.Contracts;
using LIM.ConnectorHost.Configuration;
using LIM.ConnectorHost.Persistence;
using LIM.SharedKernel.Messages;
using LIM.SharedKernel.Serialization;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace LIM.ConnectorHost.Data;

public sealed record AssignmentState
{
    public string? SourceId { get; init; }
    public bool IsReady { get; init; }
    public Guid? SnapshotRequestId { get; init; }
    public DateTimeOffset? SnapshotRequestedAt { get; init; }
    public Dictionary<Guid, int> BaseVersions { get; init; } = new();
    public IReadOnlyList<OrderChanged> Orders { get; init; } = Array.Empty<OrderChanged>();
    public IReadOnlyList<InstrumentTestMappingData> Mappings { get; init; } = Array.Empty<InstrumentTestMappingData>();
}

public sealed class AssignmentStore(InstrumentJournal journal, Lazy<Task<IConnectionMultiplexer>> redis, ConnectorHostOptions options)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<Guid, AssignmentState> _states = new();
    private readonly System.Threading.Channels.Channel<Guid> _mirror = System.Threading.Channels.Channel.CreateUnbounded<Guid>();

    public async Task<OrderQueryResult> ReadAsync(Guid instrumentId, string? barcode, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var state = await LoadAsync(instrumentId, ct);
            return new OrderQueryResult
            {
                IsReady = state.IsReady,
                Orders = state.Orders.Where(o => !o.IsCancelled && !o.IsCompleted && (barcode == null || o.Order.Specimen.Barcode == barcode))
                    .Select(o => o.Order).ToArray(), TestMappings = state.Mappings
            };
        }
        finally { _gate.Release(); }
    }

    public async Task RequestAsync(Guid instrumentId, string replyQueue, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var state = await LoadAsync(instrumentId, ct);
            if (state.SnapshotRequestedAt.HasValue && DateTimeOffset.UtcNow - state.SnapshotRequestedAt.Value < TimeSpan.FromSeconds(30)) return;
            if (state.SnapshotRequestId is { } pending)
            {
                await journal.RequeueAsync(nameof(AssignmentSnapshotRequested), pending, ct);
                await SaveAsync(instrumentId, state with { SnapshotRequestedAt = DateTimeOffset.UtcNow }, ct);
                return;
            }
            var request = new AssignmentSnapshotRequested { SourceId = options.LisSourceId, Id = Guid.NewGuid(), ConsumerInstrumentId = instrumentId, ReplyQueue = replyQueue };
            // Сначала сохраняем запрос; повторная доставка не меняет его ID.
            await journal.AppendAsync(nameof(AssignmentSnapshotRequested), request.Id, request, ct: ct);
            await SaveAsync(instrumentId, state with
            {
                SnapshotRequestId = request.Id, SnapshotRequestedAt = DateTimeOffset.UtcNow,
                BaseVersions = state.Orders.ToDictionary(order => order.Order.Id, order => order.Version)
            }, ct);
        }
        finally { _gate.Release(); }
    }

    public async Task ApplyAsync(OrderChanged change, CancellationToken ct = default)
    {
        if (change.SchemaVersion != 1 || change.IsCancelled && change.IsCompleted || OrderContractValidation.Validate(change.Order).Count > 0 || change.Version < 1 || change.SourceId != options.LisSourceId)
            throw new InvalidOperationException("Invalid assignment change.");
        await _gate.WaitAsync(ct);
        try
        {
            var state = await LoadAsync(change.Order.ConsumerInstrumentId, ct);
            var old = state.Orders.SingleOrDefault(o => o.Order.Id == change.Order.Id);
            if (old != null)
            {
                if (old.SourceId != change.SourceId) throw new InvalidOperationException("Assignment source changed.");
                if (old.Version > change.Version) return;
                if (old.Version == change.Version)
                {
                    if (JsonSerializer.Serialize(old.Order, LimJson.Options) != JsonSerializer.Serialize(change.Order, LimJson.Options) ||
                        old.IsCancelled != change.IsCancelled || old.IsCompleted != change.IsCompleted)
                        throw new InvalidOperationException("Conflicting assignment revision.");
                    return;
                }
            }
            await SaveAsync(change.Order.ConsumerInstrumentId, state with
            {
                Orders = state.Orders.Where(o => o.Order.Id != change.Order.Id).Append(change).ToArray()
            }, ct);
        }
        finally { _gate.Release(); }
    }

    public async Task ApplyAsync(AssignmentSnapshot snapshot, CancellationToken ct = default)
    {
        if (snapshot.SchemaVersion != 1 || snapshot.SourceId != options.LisSourceId || snapshot.ConsumerInstrumentId == Guid.Empty || snapshot.Orders == null || snapshot.TestMappings == null ||
            snapshot.Orders.Any(o => o.SchemaVersion != 1 || o.IsCancelled && o.IsCompleted || o.Version < 1 || OrderContractValidation.Validate(o.Order).Count > 0 ||
                o.Order.ConsumerInstrumentId != snapshot.ConsumerInstrumentId || o.SourceId != snapshot.SourceId) ||
            snapshot.Orders.GroupBy(o => o.Order.Id).Any(g => g.Count() > 1) ||
            snapshot.TestMappings.Any(m => m.ConsumerInstrumentId != snapshot.ConsumerInstrumentId || m.TestId == Guid.Empty || string.IsNullOrWhiteSpace(m.InstrumentTestCode)) ||
            snapshot.TestMappings.GroupBy(m => m.TestId).Any(group => group.Count() > 1))
            throw new InvalidOperationException("Invalid assignment snapshot.");
        await _gate.WaitAsync(ct);
        try
        {
            var state = await LoadAsync(snapshot.ConsumerInstrumentId, ct);
            if (state.SnapshotRequestId != snapshot.RequestId) return;
            foreach (var incoming in snapshot.Orders)
            {
                var previous = state.Orders.SingleOrDefault(order => order.Order.Id == incoming.Order.Id);
                if (previous != null && (previous.SourceId != incoming.SourceId || previous.Version > incoming.Version &&
                    previous.Version <= state.BaseVersions.GetValueOrDefault(incoming.Order.Id)))
                    throw new InvalidOperationException("Assignment snapshot attempts to change source or roll back a known revision.");
                if (previous != null && previous.Version == incoming.Version &&
                    (previous.IsCancelled != incoming.IsCancelled || previous.IsCompleted != incoming.IsCompleted ||
                     JsonSerializer.Serialize(previous.Order, LimJson.Options) != JsonSerializer.Serialize(incoming.Order, LimJson.Options)))
                    throw new InvalidOperationException("Conflicting assignment snapshot.");
            }
            // Обновления, пришедшие после запроса, имеют приоритет над более старым снимком.
            var merged = snapshot.Orders.Concat(state.Orders.Where(o => o.Version > state.BaseVersions.GetValueOrDefault(o.Order.Id))).GroupBy(o => o.Order.Id)
                .Select(g => g.OrderByDescending(o => o.Version).First()).ToArray();
            await SaveAsync(snapshot.ConsumerInstrumentId, state with
            {
                SourceId = snapshot.SourceId, IsReady = true, SnapshotRequestId = null, Orders = merged, Mappings = snapshot.TestMappings
            }, ct);
        }
        finally { _gate.Release(); }
    }

    private async Task<AssignmentState> LoadAsync(Guid id, CancellationToken ct)
    {
        if (!_states.TryGetValue(id, out var state)) _states[id] = state = await journal.LoadStateAsync<AssignmentState>(id, ct) ?? new();
        if (state.SourceId != null && state.SourceId != options.LisSourceId) throw new InvalidOperationException("Local assignments belong to another LIS source.");
        return state;
    }

    private async Task SaveAsync(Guid id, AssignmentState state, CancellationToken ct)
    {
        await journal.SaveStateAsync(id, state, ct);
        _states[id] = state;
        _mirror.Writer.TryWrite(id);
    }

    public async Task MirrorNextAsync(CancellationToken ct)
    {
        var id = await _mirror.Reader.ReadAsync(ct);
        try
        {
            AssignmentState state;
            await _gate.WaitAsync(ct);
            try { state = await LoadAsync(id, ct); }
            finally { _gate.Release(); }
            var connection = await redis.Value.WaitAsync(ct);
            await connection.GetDatabase().StringSetAsync($"assignments:{id}:snapshot", JsonSerializer.Serialize(state, LimJson.Options)).WaitAsync(ct);
        }
        catch { _mirror.Writer.TryWrite(id); throw; }
    }
}
