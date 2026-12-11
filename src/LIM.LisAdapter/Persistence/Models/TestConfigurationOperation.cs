namespace LIM.LisAdapter.Persistence;

/// <summary>Состояние асинхронного запроса конфигурации.</summary>
public sealed class TestConfigurationOperation
{
    public Guid Id { get; set; }
    public long Sequence { get; set; }
    public Guid ConsumerInstrumentId { get; set; }
    public string Status { get; set; } = "Pending";
    public string? Response { get; set; }
}
