namespace LIM.Infrastructure.Data;

/// <summary>Долговечный ответ на команду конфигурации тестов.</summary>
public sealed class TestConfigurationReceipt
{
    public Guid Id { get; set; }
    public string Fingerprint { get; set; } = "";
    public string Response { get; set; } = "";
}
