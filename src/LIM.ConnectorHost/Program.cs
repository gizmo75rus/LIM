using LIM.ConnectorHost.Extensions;
using Microsoft.Extensions.Hosting;
using Serilog;

Log.Logger = new LoggerConfiguration().MinimumLevel.Information().Enrich.FromLogContext().WriteTo.Console()
    .WriteTo.File("logs/log-.txt", rollingInterval: RollingInterval.Day).CreateLogger();
try
{
    using var host = Host.CreateDefaultBuilder(args)
        .ConfigureServices((context, services) => services.AddConnectorHost(context.Configuration))
        .UseSerilog().Build();
    await host.RunAsync();
    return 0;
}
catch (Exception exception) { Log.Fatal(exception, "ConnectorHost terminated"); return 1; }
finally { Log.CloseAndFlush(); }
