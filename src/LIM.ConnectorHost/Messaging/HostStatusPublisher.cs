using LIM.ConnectorHost.Persistence;
using LIM.SharedKernel.Contracts;
using LIM.SharedKernel.Messages;

namespace LIM.ConnectorHost.Messaging;

public sealed class HostStatusPublisher(InstrumentJournal journal)
{
    public async Task PublishHeartbeatAsync(string hostId, int totalInstruments, int runningInstruments)
    {
        await journal.AppendAsync(nameof(HostHeartbeat), Guid.NewGuid(), new HostHeartbeat
        {
            HostId = hostId, SentAt = DateTimeOffset.UtcNow, TotalInstruments = totalInstruments, RunningInstruments = runningInstruments
        });
    }

    public async Task PublishStatusReportAsync(IHostStatus status)
    {
        await journal.AppendAsync(nameof(HostStatusReport), Guid.NewGuid(), new HostStatusReport
        {
            HostId = status.HostId, SentAt = DateTimeOffset.UtcNow,
            Instruments = status.Instruments.Select(i => new InstrumentStatusData
            {
                ConsumerInstrumentId = i.ConsumerInstrumentId, State = i.State, LastError = i.LastError, LastHeartbeat = i.LastHeartbeat
            }).ToArray()
        });
    }
}
