using System.Text.Json;
using LIM.ConnectorHost.Configuration;
using LIM.ConnectorHost.Persistence;
using LIM.SharedKernel.Messages;
using LIM.SharedKernel.Rebus;
using LIM.SharedKernel.Serialization;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Rebus.Messages;

namespace LIM.ConnectorHost.Messaging;

public sealed class JournalOutboxSender(InstrumentJournal journal, HostBus holder, ConnectorHostOptions options,
    ILogger<JournalOutboxSender> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var types = typeof(RebusMessage).Assembly.GetTypes().Where(t => t.IsClass && !t.IsAbstract && typeof(RebusMessage).IsAssignableFrom(t))
            .Where(t => t != typeof(ExportResultData)).ToDictionary(t => t.Name);
        var kinds = types.Keys.ToHashSet();
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var bus = holder.Current;
                if (bus != null)
                {
                    var entries = await journal.ReadAsync(pendingOnly: true, ct: stoppingToken, kinds: kinds, limit: 100);
                    foreach (var entry in entries)
                    {
                        var message = entry.Data.Deserialize(types[entry.Kind], LimJson.Options)!;
                        var headers = new Dictionary<string, string> { [Headers.MessageId] = entry.Id.ToString() };
                        if (message is HostHeartbeat or HostStatusReport or InstrumentStateChanged)
                            await bus.Publish(message, headers);
                        else
                            await holder.Delivery.SendAsync(bus, message is RawInstrumentData ? options.RawDataQueue : options.LisAdapterQueue, message, entry.Id);
                        await journal.MarkSentAsync(entry, stoppingToken);
                    }
                    if (entries.Count > 0) continue;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception exception) { logger.LogError(exception, "Outbox delivery failed; pending journal entries retained"); }
            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
        }
    }
}
