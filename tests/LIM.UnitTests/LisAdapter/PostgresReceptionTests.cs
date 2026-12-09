using LIM.LisAdapter.Application;
using LIM.LisAdapter.Messaging;
using LIM.LisAdapter.Persistence;
using LIM.SharedKernel.Messages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Moq;
using Rebus.Messages;
using Rebus.Pipeline;
using Rebus.Transport;

namespace LIM.UnitTests.LisAdapter;

public sealed class AdapterPostgresFactAttribute : FactAttribute
{
    public AdapterPostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LIM_ADAPTER_TEST_POSTGRES")))
            Skip = "Требуется LIM_ADAPTER_TEST_POSTGRES с правом создания временной тестовой БД.";
    }
}

[Trait("Category", "Integration")]
public sealed class PostgresReceptionTests
{
    [AdapterPostgresFact]
    public async Task Orders_ReplayConflictAndCancellation_KeepAtomicOutbox()
    {
        await using var database = await TestDatabase.CreateAsync();
        var request = OrderValidationTests.ValidRequest();
        await using (var db = database.Open())
        {
            var service = new OrderService(db, TimeProvider.System);
            var first = await service.SubmitAsync("lis", request, default);
            var replay = await service.SubmitAsync("lis", request, default);
            Assert.Equal(first.EventId, replay.EventId);
            Assert.True(replay.IsReplay);
            await Assert.ThrowsAsync<OrderConflictException>(() => service.SubmitAsync("lis", request with { IsCancelled = true }, default));
        }
        await using (var db = database.Open())
        {
            await new OrderService(db, TimeProvider.System).SubmitAsync("lis", request with { Version = 2, IsCancelled = true }, default);
            Assert.Equal(2, await db.Outbox.CountAsync());
            Assert.Equal(2, await db.OrderRevisions.CountAsync());
            Assert.True((await db.Orders.SingleAsync()).IsCancelled);
        }
    }

    [AdapterPostgresFact]
    public async Task ConcurrentOrderReplay_CreatesOneRevisionAndOneOutboxEntry()
    {
        await using var database = await TestDatabase.CreateAsync();
        var request = OrderValidationTests.ValidRequest();
        async Task<OrderReceipt> Submit()
        {
            await using var db = database.Open();
            return await new OrderService(db, TimeProvider.System).SubmitAsync("lis", request, default);
        }
        var receipts = await Task.WhenAll(Submit(), Submit());
        Assert.Single(receipts, x => !x.IsReplay);
        await using var check = database.Open();
        Assert.Equal(1, await check.Outbox.CountAsync());
        Assert.Equal(1, await check.Orders.CountAsync());
    }

    [AdapterPostgresFact]
    public async Task Reception_StoresUnmatchedResultQcAndRawSeparatelyAndDeduplicates()
    {
        await using var database = await TestDatabase.CreateAsync();
        var id = Guid.NewGuid();
        // Даже при совпадающих ID результаты и QC имеют независимое пространство ключей.
        object[] messages =
        {
            new ReceivedTestResult { Id = id },
            new ReceivedQualityControlResult { Id = id, LotNumber = "LOT-01" },
            new RawInstrumentData { Id = id, Payload = new byte[] { 0, 2, 3, 13, 255 } }
        };
        foreach (var message in messages)
        {
            await using var db = database.Open();
            var service = new ReceptionService(db, TimeProvider.System, NullLogger<ReceptionService>.Instance);
            await service.ReceiveAsync(message, "transport", default);
            await service.ReceiveAsync(message, "transport-retry", default);
        }
        await using var check = database.Open();
        Assert.Equal(1, await check.TestResults.CountAsync());
        Assert.Equal(1, await check.QualityControls.CountAsync());
        Assert.Equal(3, await check.Inbox.CountAsync());
        Assert.Equal(new byte[] { 0, 2, 3, 13, 255 }, (await check.RawData.SingleAsync()).Payload);
    }

    [AdapterPostgresFact]
    public async Task Archive_PreservesUndeserializableMessageBeforeFailure()
    {
        await using var database = await TestDatabase.CreateAsync();
        var services = new ServiceCollection();
        services.AddDbContext<AdapterDbContext>(o => o.UseNpgsql(database.ConnectionString));
        await using var provider = services.BuildServiceProvider();
        var step = new IncomingArchiveStep(provider.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System);
        var body = new byte[] { 0xff, 0x00, 0x01 };
        var transport = new TransportMessage(new Dictionary<string, string> { [Headers.MessageId] = "bad-json" }, body);
        var context = new IncomingStepContext(transport, Mock.Of<ITransactionContext>());
        await Assert.ThrowsAsync<FormatException>(() => step.Process(context, () => throw new FormatException()));
        await using var check = database.Open();
        var stored = await check.IncomingMessages.SingleAsync();
        Assert.Equal(body, stored.Body);
        Assert.Equal(nameof(FormatException), stored.LastError);
        Assert.Null(stored.ProcessedAt);
    }

    private sealed class TestDatabase(string adminConnection, string name, string connectionString) : IAsyncDisposable
    {
        public string ConnectionString => connectionString;
        public AdapterDbContext Open() => new(new DbContextOptionsBuilder<AdapterDbContext>().UseNpgsql(connectionString).Options);

        public static async Task<TestDatabase> CreateAsync()
        {
            var admin = Environment.GetEnvironmentVariable("LIM_ADAPTER_TEST_POSTGRES")!;
            var name = "lim_adapter_test_" + Guid.NewGuid().ToString("N");
            await using var connection = new NpgsqlConnection(admin);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", connection);
            await command.ExecuteNonQueryAsync();
            var result = new TestDatabase(admin, name, new NpgsqlConnectionStringBuilder(admin) { Database = name, Pooling = false }.ConnectionString);
            try
            {
                await using var db = result.Open();
                await db.Database.EnsureCreatedAsync();
                return result;
            }
            catch { await result.DisposeAsync(); throw; }
        }

        public async ValueTask DisposeAsync()
        {
            // Имя генерируется этим тестом; исходная БД из переменной окружения не удаляется.
            if (!name.StartsWith("lim_adapter_test_", StringComparison.Ordinal) ||
                !Guid.TryParseExact(name[17..], "N", out _)) throw new InvalidOperationException("Некорректное имя тестовой БД.");
            await using var connection = new NpgsqlConnection(adminConnection);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"DROP DATABASE \"{name}\" WITH (FORCE)", connection);
            await command.ExecuteNonQueryAsync();
        }
    }
}
