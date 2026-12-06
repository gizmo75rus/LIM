namespace LIM.ConnectionManagerAdapter.Models;

/// <summary>
/// DTO для REST-запроса на создание/обновление коннектора.
/// </summary>
public class ConnectorConfigurationDto
{
    /// <summary>Ключ идемпотентности (UUID).</summary>
    public string IdempotencyKey { get; set; } = "";

    /// <summary>Конфигурация прибора.</summary>
    public InstrumentConfigurationDto? Instrument { get; set; }
}

/// <summary>
/// Конфигурация прибора в DTO.
/// </summary>
public class InstrumentConfigurationDto
{
    public Guid ConsumerInstrumentId { get; set; }
    public string Profile { get; set; } = "";
    public string SystemName { get; set; } = "";
    public string AnalyzerName { get; set; } = "";
    public string TransportMode { get; set; } = "Server";
    public string HostAddress { get; set; } = "";
    public int Port { get; set; }
    public string ExportInterval { get; set; } = "00:00:30";
}

/// <summary>
/// DTO для REST-ответа со статусом коннектора.
/// </summary>
public class ConnectorStatusDto
{
    public Guid ConsumerInstrumentId { get; set; }
    public string State { get; set; } = "";
    public string? LastError { get; set; }
    public string? LastHeartbeat { get; set; }
}
