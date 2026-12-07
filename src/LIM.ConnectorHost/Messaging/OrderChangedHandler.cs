using LIM.ConnectorHost.Data;
using LIM.ConnectorHost.Persistence;
using LIM.SharedKernel.Messages;
using Rebus.Handlers;

namespace LIM.ConnectorHost.Messaging;

public sealed class OrderChangedHandler(AssignmentStore assignments) : IHandleMessages<OrderChanged>, IHandleMessages<AssignmentSnapshot>
{
    public Task Handle(OrderChanged message) => assignments.ApplyAsync(message);
    public Task Handle(AssignmentSnapshot message) => assignments.ApplyAsync(message);
}

public sealed class ExportResultHandler(InstrumentJournal journal) : IHandleMessages<ExportResultData>
{
    public async Task Handle(ExportResultData message)
    {
        if (message.SchemaVersion != 1 || message.Id == Guid.Empty || message.ConsumerInstrumentId == Guid.Empty || string.IsNullOrWhiteSpace(message.Barcode) ||
            string.IsNullOrWhiteSpace(message.InstrumentTestCode) || message.Value == null ||
            message.Value.RawValue == null && message.Value.NumericValue == null)
            throw new InvalidOperationException("Invalid export assignment.");
        await journal.AppendAsync(nameof(ExportResultData), message.Id, message);
    }
}
