using Autofac;
using Autofac.Extensions.DependencyInjection;
using LIM.ConnectorHost.Configuration;
using LIM.ConnectorHost.Extensions;
using LIM.ConnectorHost.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Serilog;

// Serilog — инициализируем до создания Host, чтобы логи работали сразу
Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .MinimumLevel.Override("Microsoft", Serilog.Events.LogEventLevel.Warning)
    .MinimumLevel.Override("System", Serilog.Events.LogEventLevel.Warning)
    .Enrich.FromLogContext()
    .WriteTo.Console()
    .WriteTo.File("logs/log-.txt", rollingInterval: RollingInterval.Day,
        outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}")
    .CreateLogger();

var builder = Host.CreateApplicationBuilder(args);

// Конфигурация
builder.Services.Configure<ConnectorHostOptions>(
    builder.Configuration.GetSection("ConnectorHost"));

// Сервисы хоста
builder.Services.AddConnectorHost(builder.Configuration);

// Serilog
builder.Services.AddSerilog();

var host = builder.Build();

// Генерация и сохранение HostId при первом запуске
var options = host.Services.GetRequiredService<IOptions<ConnectorHostOptions>>().Value;
if (string.IsNullOrWhiteSpace(options.HostId))
{
    var configStore = host.Services.GetRequiredService<LocalConfigStore>();
    var existing = await configStore.LoadAsync();
    if (existing == null || string.IsNullOrWhiteSpace(existing.HostId))
    {
        var newHostId = Guid.NewGuid().ToString("N");
        await configStore.SaveAsync(newHostId, []);
        Log.Information("Generated new HostId: {HostId}", newHostId);
    }
}

try
{
    Log.Information("Starting LIM.ConnectorHost");
    await host.RunAsync();
    return 0;
}
catch (Exception ex)
{
    Log.Fatal(ex, "Host terminated unexpectedly");
    return 1;
}
finally
{
    Log.CloseAndFlush();
}
