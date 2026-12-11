namespace LIM.LisAdapter.Persistence;

/// <summary>Локальная копия подтверждённой менеджером конфигурации.</summary>
public sealed class StoredTestConfiguration
{
    public Guid ConsumerInstrumentId { get; set; }
    public long RequestSequence { get; set; }
    public string Payload { get; set; } = "";
}
