using LIM.LisAdapter.Api;
using LIM.LisAdapter.Application;
using LIM.LisAdapter.Messaging;
using LIM.LisAdapter.Persistence;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
var connection = builder.Configuration.GetConnectionString("AdapterDatabase");
if (string.IsNullOrWhiteSpace(connection)) throw new InvalidOperationException("Требуется ConnectionStrings:AdapterDatabase.");

builder.Services.AddDbContext<AdapterDbContext>(o => o.UseNpgsql(connection));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<OrderService>();
builder.Services.AddScoped<ReceptionService>();
builder.Services.AddScoped<AssignmentSnapshotService>();
builder.Services.AddScoped<TestConfigurationService>();
builder.Services.AddSingleton<AdapterBus>();
builder.Services.AddOptions<AdapterApiOptions>().BindConfiguration("AdapterApi")
    .Validate(o => !string.IsNullOrWhiteSpace(o.SourceId), "Требуется SourceId.")
    .Validate(o => o.ApiKey.Length >= 32, "Ключ API должен содержать не менее 32 символов.")
    .Validate(o => o.AllowedInstrumentIds.Length > 0 && o.AllowedInstrumentIds.All(id => id != Guid.Empty),
        "Требуется список разрешённых экземпляров оборудования.")
    .Validate(o => o.BarcodeUniquenessMonths >= 1 && o.BarcodeUniquenessAdditionalDays >= 0,
        "Срок уникальности штрихкода должен составлять не менее одного календарного месяца.").ValidateOnStart();
builder.Services.AddOptions<BrokerOptions>().BindConfiguration("RabbitMQ")
    .Validate(o => Uri.TryCreate(o.ConnectionString, UriKind.Absolute, out var uri) && uri.Scheme is "amqp" or "amqps",
        "Требуется RabbitMQ:ConnectionString.")
    .Validate(o => !string.IsNullOrWhiteSpace(o.InputQueue) && !string.IsNullOrWhiteSpace(o.RawInputQueue) &&
        !string.IsNullOrWhiteSpace(o.ConnectorHostQueue) && o.InputQueue != o.RawInputQueue &&
        o.ConnectorHostQueue != o.InputQueue && o.ConnectorHostQueue != o.RawInputQueue,
        "Очереди должны иметь разные непустые имена.").ValidateOnStart();
builder.Services.AddHostedService<RebusService>();
builder.Services.AddHostedService<OutboxSender>();
builder.Services.AddHostedService<TestConfigurationRefreshService>();
builder.Services.AddControllers();
builder.Services.AddProblemDetails();

var app = builder.Build();

// В режиме разработки прототип использует отдельную пересоздаваемую БД.
if (app.Environment.IsDevelopment())
{
    app.Services.EnsureDbCreated();
}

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
        await db.Orders.Select(entry => new { entry.ConsumerInstrumentId, entry.SpecimenId, entry.IsCompleted }).FirstOrDefaultAsync(ct);
        await db.Specimens.Select(entry => new { entry.CollectedAt, entry.UniqueUntil, entry.UniquenessMonths, entry.UniquenessAdditionalDays }).FirstOrDefaultAsync(ct);
        await db.OrderRevisions.Select(entry => new { entry.SpecimenId, entry.Payload, entry.Barcode, entry.IsCompleted }).FirstOrDefaultAsync(ct);
        await db.ResultMatchChanges.AnyAsync(ct);
        return bus.IsReady ? Results.Ok(new { Status = "Ready" }) : Results.StatusCode(503);
    }
    catch (Exception) when (!ct.IsCancellationRequested) { return Results.StatusCode(503); }
});
app.MapControllers();
await app.RunAsync();

public partial class Program;
