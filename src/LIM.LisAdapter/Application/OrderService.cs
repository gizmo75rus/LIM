using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using LIM.LisAdapter.Persistence;
using LIM.SharedKernel.Messages;
using Microsoft.EntityFrameworkCore;
using LIM.LisAdapter.Api;
using Microsoft.Extensions.Options;

namespace LIM.LisAdapter.Application;

public sealed record SubmitOrderRequest(int Version, bool IsCancelled, OrderData Order,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsCompleted = false);
public sealed record OrderReceipt(Guid OrderId, int Version, Guid EventId, bool IsReplay);
public sealed class OrderConflictException(string message) : Exception(message);
public sealed class OrderMappingException(string message, bool unavailable = false) : Exception(message)
{
    public bool Unavailable { get; } = unavailable;
}

public sealed class OrderService(AdapterDbContext db, TimeProvider clock, IOptions<AdapterApiOptions>? api = null)
{
    public async Task<OrderReceipt> SubmitAsync(string sourceId, SubmitOrderRequest request, CancellationToken ct)
    {
        var errors = OrderValidation.Validate(request);
        if (errors.Count != 0) throw new ArgumentException(string.Join(" ", errors));
        var json = JsonSerializer.Serialize(request, JsonDefaults.Options);
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await DatabaseLock.AcquireAsync(db, $"specimen:{sourceId.Length}:{sourceId}:{request.Order.Specimen.Barcode}", ct);
        await DatabaseLock.AcquireAsync(db, $"instrument-orders:{request.Order.ConsumerInstrumentId}", ct);
        await DatabaseLock.AcquireAsync(db, $"order:{request.Order.Id}", ct);
        var stored = await db.Orders.SingleOrDefaultAsync(x => x.Id == request.Order.Id, ct);
        if (stored is not null && stored.SourceId != sourceId)
            throw new OrderConflictException("Задание принадлежит другому источнику.");
        if (stored is not null && JsonSerializer.Deserialize<OrderData>(stored.Payload, JsonDefaults.Options)!
                .ConsumerInstrumentId != request.Order.ConsumerInstrumentId)
            throw new OrderConflictException("Прибор существующего задания изменить нельзя; отмените задание и создайте новое.");

        var previous = await db.OrderRevisions.FindAsync(new object[] { request.Order.Id, request.Version }, ct);
        if (previous is not null)
        {
            if (previous.Fingerprint != fingerprint)
                throw new OrderConflictException("Эта версия уже принята с другими данными.");
            await transaction.CommitAsync(ct);
            return new(request.Order.Id, request.Version, previous.EventId, true);
        }

        if (request.Version != (stored?.Version ?? 0) + 1)
            throw new OrderConflictException("Ожидается следующая последовательная версия задания, начиная с 1.");
        if (request.IsCancelled && request.IsCompleted)
            throw new OrderConflictException("Задание нельзя одновременно отменить и завершить.");
        if (stored is { IsCancelled: true } or { IsCompleted: true })
            throw new OrderConflictException("Завершённое или отменённое задание изменить нельзя; создайте новое.");

        var submittedSpecimen = request.Order.Specimen;
        var collectedAt = submittedSpecimen.CollectedAt!.Value.ToUniversalTime();
        var specimen = await db.Specimens.SingleOrDefaultAsync(x => x.SourceId == sourceId &&
            x.Barcode == submittedSpecimen.Barcode && x.CollectedAt == collectedAt, ct);
        if (stored is not null && (specimen is null || stored.SpecimenId != specimen.Id))
            throw new OrderConflictException("Пробирку существующего задания изменить нельзя; создайте новое задание.");
        if (specimen is not null && specimen.BiomaterialType != (int)submittedSpecimen.BiomaterialType)
            throw new OrderConflictException("Для одной пробирки указан другой тип биоматериала.");
        if (specimen is null)
        {
            if (request.IsCancelled || request.IsCompleted) throw new OrderConflictException("Нельзя закрыть отсутствующее задание.");
            var options = api?.Value ?? new AdapterApiOptions();
            if (options.BarcodeUniquenessMonths < 1 || options.BarcodeUniquenessAdditionalDays < 0)
                throw new InvalidOperationException("Срок уникальности штрихкода должен быть не меньше одного календарного месяца.");
            DateTimeOffset until;
            try { until = submittedSpecimen.CollectedAt.Value.AddMonths(options.BarcodeUniquenessMonths)
                    .AddDays(options.BarcodeUniquenessAdditionalDays).ToUniversalTime(); }
            catch (ArgumentOutOfRangeException) { throw new OrderConflictException("Дата забора выходит за допустимые пределы срока уникальности."); }
            if (await db.Specimens.AnyAsync(x => x.SourceId == sourceId && x.Barcode == submittedSpecimen.Barcode &&
                x.CollectedAt < until && collectedAt < x.UniqueUntil, ct))
                throw new OrderConflictException("Период использования штрихкода пересекается с периодом другой пробирки клиники.");
            specimen = new StoredSpecimen
            {
                Id = Guid.NewGuid(), SourceId = sourceId, Barcode = submittedSpecimen.Barcode,
                CollectedAt = collectedAt, UniqueUntil = until, BiomaterialType = (int)submittedSpecimen.BiomaterialType,
                UniquenessMonths = options.BarcodeUniquenessMonths, UniquenessAdditionalDays = options.BarcodeUniquenessAdditionalDays
            };
            db.Specimens.Add(specimen);
        }

        if (!request.IsCancelled && !request.IsCompleted && await db.Orders.AnyAsync(x => x.ConsumerInstrumentId == request.Order.ConsumerInstrumentId &&
            x.Barcode == request.Order.Specimen.Barcode && !x.IsCancelled && !x.IsCompleted && x.Id != request.Order.Id, ct))
            throw new OrderConflictException("Для этого прибора и штрихкода уже существует активное задание.");

        OrderData canonicalOrder;
        if (request.IsCancelled || request.IsCompleted)
        {
            if (stored is null) throw new OrderConflictException("Нельзя закрыть отсутствующее задание.");
            var original = JsonSerializer.Deserialize<OrderData>(stored.Payload, JsonDefaults.Options)!;
            if (original.Specimen.Barcode != request.Order.Specimen.Barcode || original.Tests.Count != request.Order.Tests.Count || request.Order.Tests.Any(test =>
                !original.Tests.Any(old => old.Id == test.Id && (test.TestId == Guid.Empty || old.TestId == test.TestId) &&
                    (string.IsNullOrWhiteSpace(test.LisTestId) || old.LisTestId == test.LisTestId))))
                throw new OrderConflictException("Закрытие должно содержать назначения текущей версии задания.");
            canonicalOrder = request.Order with { Tests = original.Tests, TestConfigurationVersion = original.TestConfigurationVersion };
        }
        else
        {
            await DatabaseLock.AcquireAsync(db, $"test-configuration:{request.Order.ConsumerInstrumentId}", ct);
            var configRow = await db.TestConfigurations.AsNoTracking().SingleOrDefaultAsync(
                x => x.ConsumerInstrumentId == request.Order.ConsumerInstrumentId, ct);
            if (configRow is null) throw new OrderMappingException("Конфигурация тестов ещё не получена от менеджера.", true);
            var config = JsonSerializer.Deserialize<InstrumentTestConfiguration>(configRow.Payload, JsonDefaults.Options)
                ?? throw new OrderMappingException("Конфигурация тестов недоступна.", true);
            var tests = new List<OrderedTestData>();
            foreach (var test in request.Order.Tests)
            {
                var matches = config.Tests.Where(x => x.IsEnabled &&
                    (test.TestId == Guid.Empty || x.TestId == test.TestId) &&
                    (string.IsNullOrWhiteSpace(test.LisTestId) || x.LisTestId == test.LisTestId)).ToArray();
                if (matches.Length != 1 || string.IsNullOrWhiteSpace(matches[0].InstrumentTestCode))
                    throw new OrderMappingException("Не найдено однозначное активное соответствие для назначения " + test.Id);
                var mapping = matches[0];
                if (new[] { mapping.InstrumentTestCode, mapping.InstrumentAssayNumber?.ToString() }.Any(value =>
                    value?.Any(ch => char.IsControl(ch) || ch is '|' or '^' or '~' or '\\' or '&') == true))
                    throw new OrderMappingException("Код анализа содержит недопустимые символы протокола.");
                tests.Add(test with { TestId = mapping.TestId, LisTestId = mapping.LisTestId,
                    InstrumentTestCode = mapping.InstrumentTestCode, InstrumentAssayNumber = mapping.InstrumentAssayNumber?.ToString() });
            }
            canonicalOrder = request.Order with { Tests = tests, TestConfigurationVersion = config.Version };
        }
        var canonicalErrors = LIM.SharedKernel.Contracts.OrderContractValidation.Validate(canonicalOrder);
        if (canonicalErrors.Count > 0) throw new OrderMappingException(string.Join(" ", canonicalErrors));

        var changed = new OrderChanged
        {
            Id = Guid.NewGuid(), SourceId = sourceId, Version = request.Version,
            IsCancelled = request.IsCancelled, IsCompleted = request.IsCompleted, ChangedAt = clock.GetUtcNow(), Order = canonicalOrder
        };
        if (stored is null)
        {
            stored = new StoredOrder { Id = request.Order.Id, SourceId = sourceId };
            db.Orders.Add(stored);
        }
        stored.Version = request.Version;
        stored.ConsumerInstrumentId = request.Order.ConsumerInstrumentId;
        stored.SpecimenId = specimen.Id;
        stored.IsCancelled = request.IsCancelled;
        stored.IsCompleted = request.IsCompleted;
        stored.Barcode = request.Order.Specimen.Barcode;
        stored.Payload = JsonSerializer.Serialize(canonicalOrder, JsonDefaults.Options);
        db.OrderRevisions.Add(new OrderRevision
        {
            OrderId = stored.Id, Version = request.Version, Fingerprint = fingerprint, EventId = changed.Id,
            Payload = stored.Payload, IsCancelled = request.IsCancelled, IsCompleted = request.IsCompleted,
            ConsumerInstrumentId = stored.ConsumerInstrumentId, SourceId = stored.SourceId, Barcode = canonicalOrder.Specimen.Barcode,
            SpecimenId = specimen.Id
        });
        db.Outbox.Add(new OutboxMessage
        {
            Id = changed.Id, CreatedAt = changed.ChangedAt,
            Payload = JsonSerializer.Serialize(changed, JsonDefaults.Options)
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new(stored.Id, stored.Version, changed.Id, false);
    }
}

public static class JsonDefaults
{
    public static JsonSerializerOptions Options => SharedKernel.Serialization.LimJson.Options;
}
