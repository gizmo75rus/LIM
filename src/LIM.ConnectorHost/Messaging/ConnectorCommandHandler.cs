using LIM.ConnectorHost.Connectors;
using LIM.ConnectorHost.Persistence;
using LIM.SharedKernel.Messages;
using LIM.SharedKernel.Serialization;
using Rebus.Handlers;

namespace LIM.ConnectorHost.Messaging;

public sealed class ConnectorCommandHandler(IConnectorManager manager, InstrumentJournal journal) :
    IHandleMessages<ApplyConnectorConfiguration>, IHandleMessages<RemoveInstrument>, IHandleMessages<RestartInstrument>
{
    public Task Handle(ApplyConnectorConfiguration command) => ExecuteAsync(command.TargetHostId, command.IdempotencyKey,
        command.Configuration.ConsumerInstrumentId, command, () => manager.ApplyConfigurationAsync(command.Configuration));
    public Task Handle(RemoveInstrument command) => ExecuteAsync(command.TargetHostId, command.IdempotencyKey,
        command.ConsumerInstrumentId, command, () => manager.RemoveInstrumentAsync(command.ConsumerInstrumentId));
    public Task Handle(RestartInstrument command) => ExecuteAsync(command.TargetHostId, command.IdempotencyKey,
        command.ConsumerInstrumentId, command, () => manager.RestartInstrumentAsync(command.ConsumerInstrumentId));

    private async Task ExecuteAsync(string target, string key, Guid instrument, object command, Func<Task> action)
    {
        if (target != "*" && target != manager.GetHostStatus().HostId) throw new InvalidOperationException("Command targets another host.");
        if (instrument == Guid.Empty || string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("Command identity required.");
        var id = InstrumentIdentity.Create(manager.GetHostStatus().HostId, key);
        var semantic = System.Text.Json.Nodes.JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(command, command.GetType(), LimJson.Options))!;
        if (semantic is System.Text.Json.Nodes.JsonObject obj) obj.Remove("sentAt");
        var fingerprint = InstrumentIdentity.Hash(command.GetType().Name + semantic.ToJsonString());
        var completed = await journal.LoadStateAsync<CommandCompletion>(id);
        if (completed != null)
        {
            if (completed.Fingerprint != fingerprint) throw new InvalidOperationException("Command idempotency key reused with different content.");
            return;
        }
        var firstAttempt = await journal.AppendAsync("CommandStarted", id, command, fingerprint);
        // После неопределённого завершения перезапуска не прерываем уже восстановленный работающий экземпляр повторно.
        if (command is not RestartInstrument || firstAttempt ||
            manager.GetInstances().GetValueOrDefault(instrument)?.State != LIM.SharedKernel.Enums.ConnectorState.Running)
            await action();
        await journal.SaveStateAsync(id, new CommandCompletion(fingerprint));
    }
}

public sealed record CommandCompletion(string Fingerprint);
