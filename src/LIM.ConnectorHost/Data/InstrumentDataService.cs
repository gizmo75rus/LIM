using System.Text.Json;
using LIM.Connector.Abstraction;
using LIM.ConnectorHost.Persistence;
using LIM.SharedKernel.Contracts;
using LIM.SharedKernel.Messages;
using LIM.SharedKernel.Serialization;

namespace LIM.ConnectorHost.Data;

public sealed class InstrumentDataService(InstrumentJournal journal, AssignmentStore assignments) : IInstrumentDataService
{
    public async Task<IOrderQueryResult> GetOrdersAsync(Guid consumerInstrumentId, string? barcode = null, CancellationToken cancellationToken = default) =>
        await assignments.ReadAsync(consumerInstrumentId, barcode, cancellationToken);

    public Task<AcceptanceStatus> AcceptOrderAsync(IReceivedOrder order, CancellationToken cancellationToken = default) =>
        AcceptAsync(nameof(ReceivedOrder), order.Id, order, order.RawMessage, cancellationToken);
    public Task<AcceptanceStatus> SaveRecordAsync(IProtocolRecord record, CancellationToken cancellationToken = default) =>
        AcceptAsync(nameof(ProtocolRecordData), record.Id, record, null, cancellationToken);
    public Task<AcceptanceStatus> SaveMessageAsync(IReceivedInstrumentMessage message, CancellationToken cancellationToken = default) =>
        AcceptAsync(nameof(ReceivedInstrumentMessage), message.Id, message, message.RawMessage, cancellationToken);
    public Task<AcceptanceStatus> AcceptResultAsync(IReceivedTestResult result, CancellationToken cancellationToken = default) =>
        AcceptAsync(nameof(ReceivedTestResult), result.Id, result, result.RawMessage, cancellationToken);
    public Task<AcceptanceStatus> AcceptQualityControlAsync(IReceivedQualityControlResult result, CancellationToken cancellationToken = default) =>
        AcceptAsync(nameof(ReceivedQualityControlResult), result.Id, result, result.RawMessage, cancellationToken);
    public Task<AcceptanceStatus> CaptureRawAsync(IRawInstrumentData data, CancellationToken cancellationToken = default) =>
        AcceptAsync(nameof(RawInstrumentData), data.Id, data, null, cancellationToken);

    private async Task<AcceptanceStatus> AcceptAsync(string kind, Guid id, object value, string? raw, CancellationToken ct)
    {
        var semantic = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(value, value.GetType(), LimJson.Options))!;
        if (semantic is System.Text.Json.Nodes.JsonObject obj)
        {
            obj.Remove("receivedAt");
            if (obj["context"] is System.Text.Json.Nodes.JsonObject context)
            {
                context.Remove("receivedAt"); context.Remove("remoteAddress");
                context.Remove("sessionId"); context.Remove("acquisitionId");
            }
            if (value is IReceivedInstrumentMessage { LogicalMessage: not null }) obj.Remove("rawMessage");
        }
        var added = await journal.AppendAsync(kind, id, value, InstrumentIdentity.Hash(semantic.ToJsonString()), ct);
        return added ? AcceptanceStatus.Accepted : AcceptanceStatus.AlreadyAccepted;
    }

    public async Task<IReadOnlyList<IExportResult>> GetExportResultsAsync(Guid consumerInstrumentId, CancellationToken cancellationToken = default)
    {
        var completed = await journal.ReadAsync(nameof(ExportDeliveryCompleted), ct: cancellationToken);
        var ids = completed.Select(entry => entry.Data.Deserialize<ExportDeliveryCompleted>(LimJson.Options)!)
            .Where(entry => entry.ConsumerInstrumentId == consumerInstrumentId).SelectMany(entry => entry.ResultIds).ToHashSet();
        return (await journal.ReadAsync(nameof(ExportResultData), ct: cancellationToken))
            .Select(entry => entry.Data.Deserialize<ExportResultData>(LimJson.Options)!)
            .Where(result => result.ConsumerInstrumentId == consumerInstrumentId && !ids.Contains(result.Id)).ToArray();
    }

    public async Task CompleteExportAsync(Guid consumerInstrumentId, IReadOnlyCollection<Guid> resultIds, CancellationToken cancellationToken = default)
    {
        var ids = resultIds.Distinct().Order().ToArray();
        var stored = (await journal.ReadAsync(nameof(ExportResultData), ct: cancellationToken))
            .Select(entry => entry.Data.Deserialize<ExportResultData>(LimJson.Options)!)
            .Where(result => result.ConsumerInstrumentId == consumerInstrumentId).Select(result => result.Id).ToHashSet();
        if (ids.Any(id => !stored.Contains(id))) throw new InvalidOperationException("Unknown export result.");
        var key = InstrumentIdentity.Create(consumerInstrumentId.ToString(), string.Join(',', ids));
        await journal.AppendAsync(nameof(ExportDeliveryCompleted), key, new ExportDeliveryCompleted
        {
            Id = key, ConsumerInstrumentId = consumerInstrumentId, ResultIds = ids, CompletedAt = DateTimeOffset.UtcNow
        }, InstrumentIdentity.Hash(consumerInstrumentId + string.Join(',', ids)), cancellationToken);
    }
}
