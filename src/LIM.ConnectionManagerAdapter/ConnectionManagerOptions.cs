namespace LIM.ConnectionManagerAdapter;

/// <summary>
/// Опции адаптера.
/// </summary>
public class ConnectionManagerOptions
{
    public AdapterRabbitMQConnection RabbitMQConnection { get; set; } = new();
    public string ApiKey { get; set; } = "";
    public string ConnectorHostQueue { get; set; } = "lim.connector-host";
    public string TargetHostId { get; set; } = "*";
}

/// <summary>
/// Параметры подключения к RabbitMQ для адаптера.
/// </summary>
public class AdapterRabbitMQConnection
{
    public string Queue { get; set; } = "lim.connection-manager-adapter";
    public string HostName { get; set; } = "localhost";
    public int Port { get; set; } = 5672;
    public string UserName { get; set; } = "lim";
    public string Password { get; set; } = "lim";
    public string VirtualHost { get; set; } = "";
    public string ExchangeName { get; set; } = "lim.direct";
    public string ExchangeTopicName { get; set; } = "lim.topic";
}
