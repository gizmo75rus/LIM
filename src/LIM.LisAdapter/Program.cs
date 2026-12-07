using LIM.LisAdapter.Api;
using LIM.LisAdapter.Application;
using LIM.LisAdapter.Messaging;
using LIM.LisAdapter.Persistence;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
var connection = builder.Configuration.GetConnectionString("AdapterDatabase");
// Печать начальной схемы не требует подключения к серверу и секретов API.
if (args.Contains("--print-schema", StringComparer.Ordinal))
{
    await using var db = new AdapterDbContext(new DbContextOptionsBuilder<AdapterDbContext>()
        .UseNpgsql("Host=localhost;Database=lim_adapter_schema;Username=unused").Options);
    Console.WriteLine("BEGIN;\n" + db.Database.GenerateCreateScript() + "\nCOMMIT;");
    return;
}
if (string.IsNullOrWhiteSpace(connection)) throw new InvalidOperationException("Требуется ConnectionStrings:AdapterDatabase.");

builder.Services.AddDbContext<AdapterDbContext>(o => o.UseNpgsql(connection));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<OrderService>();
builder.Services.AddScoped<ReceptionService>();
builder.Services.AddScoped<AssignmentSnapshotService>();
builder.Services.AddSingleton<AdapterBus>();
builder.Services.AddOptions<AdapterApiOptions>().BindConfiguration("AdapterApi")
    .Validate(o => o.TestMappings.All(m => m.ConsumerInstrumentId != Guid.Empty && m.TestId != Guid.Empty && !string.IsNullOrWhiteSpace(m.InstrumentTestCode)) &&
        o.TestMappings.GroupBy(m => (m.ConsumerInstrumentId, m.TestId)).All(g => g.Count() == 1), "Некорректные или повторяющиеся сопоставления тестов.")
    .Validate(o => !string.IsNullOrWhiteSpace(o.SourceId), "Требуется SourceId.")
    .Validate(o => o.ApiKey.Length >= 32, "Ключ API должен содержать не менее 32 символов.")
    .Validate(o => o.AllowedInstrumentIds.Length > 0 && o.AllowedInstrumentIds.All(id => id != Guid.Empty),
        "Требуется список разрешённых экземпляров оборудования.").ValidateOnStart();
builder.Services.AddOptions<BrokerOptions>().BindConfiguration("RabbitMQ")
    .Validate(o => Uri.TryCreate(o.ConnectionString, UriKind.Absolute, out var uri) && uri.Scheme is "amqp" or "amqps",
        "Требуется RabbitMQ:ConnectionString.")
    .Validate(o => !string.IsNullOrWhiteSpace(o.InputQueue) && !string.IsNullOrWhiteSpace(o.RawInputQueue) &&
        !string.IsNullOrWhiteSpace(o.ConnectorHostQueue) && o.InputQueue != o.RawInputQueue &&
        o.ConnectorHostQueue != o.InputQueue && o.ConnectorHostQueue != o.RawInputQueue,
        "Очереди должны иметь разные непустые имена.").ValidateOnStart();
builder.Services.AddHostedService<RebusService>();
builder.Services.AddHostedService<OutboxSender>();
builder.Services.AddControllers();
builder.Services.AddProblemDetails();

var app = builder.Build();
app.UseExceptionHandler();
app.UseMiddleware<ApiKeyMiddleware>();
app.MapGet("/health/live", () => Results.Ok(new { Status = "Alive" }));
app.MapGet("/health/ready", async (AdapterDbContext db, AdapterBus bus, CancellationToken ct) =>
{
    try
    {
        // Запрос проверяет не только соединение, но и применение схемы.
        await db.Inbox.AnyAsync(ct);
        await db.Outbox.Select(entry => new { entry.Kind, entry.DestinationQueue }).FirstOrDefaultAsync(ct);
        await db.InstrumentEvents.AnyAsync(ct);
        await db.RawData.Select(entry => new { entry.IsWriteAttempt, entry.Profile }).FirstOrDefaultAsync(ct);
        await db.Orders.Select(entry => entry.ConsumerInstrumentId).FirstOrDefaultAsync(ct);
        return bus.IsReady ? Results.Ok(new { Status = "Ready" }) : Results.StatusCode(503);
    }
    catch (Exception) when (!ct.IsCancellationRequested) { return Results.StatusCode(503); }
});
app.MapControllers();
await app.RunAsync();

public partial class Program;
