using Autofac;
using Autofac.Extensions.DependencyInjection;
using LIM.ConnectionManagerAdapter;
using LIM.ConnectionManagerAdapter.Middleware;
using LIM.ConnectionManagerAdapter.Services;
using LIM.SharedKernel.Rebus;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Rebus.Bus;
using Rebus.Config;
using Rebus.Serialization.Json;
using Serilog;
using Serilog.Events;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

// Конфигурация
builder.Services.Configure<ConnectionManagerOptions>(
    builder.Configuration.GetSection("ConnectionManagerAdapter"));

// Redis
var redisSection = builder.Configuration.GetSection("ConnectionManagerAdapter:Redis");
var redisConnectionString = redisSection.GetValue<string>("ConnectionString") ?? "localhost:6379";
builder.Services.AddSingleton<IConnectionMultiplexer>(sp =>
{
    var logger = sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<IConnectionMultiplexer>>();
    return ConnectionMultiplexer.Connect(redisConnectionString);
});

// Сервисы
builder.Services.AddSingleton<IdempotencyService>();
builder.Services.AddSingleton<CommandPublisher>();
builder.Services.AddSingleton<InstrumentStatusCache>();

// Autofac + Rebus
var containerBuilder = new ContainerBuilder();
containerBuilder.Populate(builder.Services);
containerBuilder.RegisterModule(new AutofacRebusModule());
var container = containerBuilder.Build();
builder.Services.AddSingleton<IBus>(sp => container.Resolve<IBus>());

// Serilog
builder.Host.UseSerilog((context, loggerConfig) =>
    loggerConfig.ReadFrom
        .Configuration(context.Configuration)
        .Enrich.WithProperty("Application", "LIM.ConnectionManagerAdapter")
        .Enrich.FromLogContext());

builder.Services.AddControllers();
builder.Services.AddProblemDetails();

var app = builder.Build();

app.UseExceptionHandler();
app.UseMiddleware<AuthMiddleware>();
app.UseMiddleware<RateLimitMiddleware>();
app.MapControllers();

await app.RunAsync();

public partial class Program;
