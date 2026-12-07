namespace LIM.ConnectorHost.Configuration;

/// <summary>
/// Основные настройки хоста коннекторов.
/// </summary>
public class ConnectorHostOptions
{
    /// <summary>
    /// Идентификатор хоста (GUID, генерируется при первом запуске, если пустой).
    /// </summary>
    public string HostId { get; set; } = "";

    /// <summary>
    /// Путь к локальному JSON-файлу конфигурации для офлайн-запуска.
    /// </summary>
    public string ConfigFile { get; set; } = "connector-host.json";
    public string JournalDirectory { get; set; } = "data/journal";
    public string LisAdapterQueue { get; set; } = "lim.lis-adapter";
    public string RawDataQueue { get; set; } = "lim.lis-adapter.raw";
    public string LisSourceId { get; set; } = "local-lis";

    /// <summary>
    /// Параметры подключения к RabbitMQ.
    /// </summary>
    public RabbitMQConnection RabbitMQConnection { get; set; } = new();

    /// <summary>
    /// Параметры подключения к Redis.
    /// </summary>
    public RedisOptions Redis { get; set; } = new();

    /// <summary>
    /// Параметры логирования.
    /// </summary>
    public LoggingOptions Logging { get; set; } = new();
}

/// <summary>
/// Параметры подключения к RabbitMQ.
/// </summary>
public class RabbitMQConnection
{
    public string HostName { get; set; } = "localhost";
    public int Port { get; set; } = 5672;
    public string UserName { get; set; } = "lim";
    public string Password { get; set; } = "lim";
    public string VirtualHost { get; set; } = "";
    public string ExchangeName { get; set; } = "lim.direct";
    public string ExchangeTopicName { get; set; } = "lim.topic";
    public string Queue { get; set; } = "lim.connector-host";
}

/// <summary>
/// Параметры подключения к Redis.
/// </summary>
public class RedisOptions
{
    public string ConnectionString { get; set; } = "localhost:6379";
}

/// <summary>
/// Параметры логирования.
/// </summary>
public class LoggingOptions
{
    public string Level { get; set; } = "Information";
    public string FilePath { get; set; } = "logs/log-.txt";
}
