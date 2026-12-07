using Autofac;
using Autofac.Extensions.DependencyInjection;
using LIM.ConnectionManagerAdapter;
using LIM.ConnectionManagerAdapter.Middleware;
using LIM.ConnectionManagerAdapter.Services;
using LIM.SharedKernel.Rebus;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Serilog;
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
builder.Host.UseServiceProviderFactory(new AutofacServiceProviderFactory());
builder.Host.ConfigureContainer<ContainerBuilder>(container => container.RegisterModule(
    new AutofacRebusModule("ConnectionManagerAdapter:RabbitMQConnection", typeof(HostStatusReportHandler).Assembly)));
builder.Services.AddHostedService<RebusLifecycleService>();

// Serilog
builder.Host.UseSerilog((context, loggerConfig) =>
    loggerConfig.ReadFrom
        .Configuration(context.Configuration)
        .Enrich.WithProperty("Application", "LIM.ConnectionManagerAdapter")
        .Enrich.FromLogContext());

builder.Services.AddControllers().AddJsonOptions(o =>
{
    var json = LIM.SharedKernel.Serialization.LimJson.Options;
    o.JsonSerializerOptions.PropertyNamingPolicy = json.PropertyNamingPolicy;
    o.JsonSerializerOptions.PropertyNameCaseInsensitive = json.PropertyNameCaseInsensitive;
    o.JsonSerializerOptions.NumberHandling = json.NumberHandling;
});
builder.Services.AddProblemDetails();

var app = builder.Build();

app.UseExceptionHandler();
app.UseMiddleware<AuthMiddleware>();
app.UseMiddleware<RateLimitMiddleware>();
app.MapControllers();

await app.RunAsync();

public partial class Program;
