using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LIM.Infrastructure.Data;
using LIM.SharedKernel.Messages;
using LIM.SharedKernel.Serialization;
using LIM.WebApp.Controllers.v1;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LIM.WebApp.Services;

/// <summary>Применяет команду и сохраняет ответ для идемпотентной повторной доставки.</summary>
public sealed class TestConfigurationRequestProcessor(AppDbContext db)
{
    public async Task<InstrumentTestConfigurationResponse> ProcessAsync(InstrumentTestConfigurationRequest request, CancellationToken ct)
    {
        if (request.Id == Guid.Empty || request.ConsumerInstrumentId == Guid.Empty)
            throw new ArgumentException("Идентификаторы запроса и прибора обязательны.");
        var json = JsonSerializer.Serialize(request, LimJson.Options);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(json));
        var fingerprint = Convert.ToHexString(hash);
        var lockId = BinaryPrimitives.ReadInt64BigEndian(SHA256.HashData(request.Id.ToByteArray()));
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({lockId})", ct);
        var receipt = await db.TestConfigurationReceipts.FindAsync([request.Id], ct);
        if (receipt is not null)
        {
            if (receipt.Fingerprint != fingerprint) throw new InvalidOperationException("Идентификатор команды повторно использован с другими данными.");
            var previous = JsonSerializer.Deserialize<InstrumentTestConfigurationResponse>(receipt.Response, LimJson.Options)!;
            await transaction.CommitAsync(ct);
            return previous;
        }

        var controller = new InstrumentTestsController(db);
        var result = request.Update is null
            ? await controller.Get(request.ConsumerInstrumentId, ct)
            : await controller.Put(request.ConsumerInstrumentId, request.Update, ct);
        // В том числе после конфликта версии нельзя повторно сохранить отклонённые изменения.
        db.ChangeTracker.Clear();
        var response = result switch
        {
            OkObjectResult { Value: InstrumentTestConfiguration configuration } =>
                new InstrumentTestConfigurationResponse(request.Id, request.ConsumerInstrumentId, "Applied", configuration, null),
            ConflictResult => new InstrumentTestConfigurationResponse(request.Id, request.ConsumerInstrumentId, "Conflict", null, null),
            NotFoundResult => new InstrumentTestConfigurationResponse(request.Id, request.ConsumerInstrumentId, "NotFound", null, null),
            BadRequestObjectResult invalid => new InstrumentTestConfigurationResponse(request.Id, request.ConsumerInstrumentId, "Invalid", null, invalid.Value?.ToString()),
            BadRequestResult => new InstrumentTestConfigurationResponse(request.Id, request.ConsumerInstrumentId, "Invalid", null, null),
            _ => throw new InvalidOperationException("Неизвестный результат обработки конфигурации тестов.")
        };
        db.TestConfigurationReceipts.Add(new TestConfigurationReceipt
        {
            Id = request.Id, Fingerprint = fingerprint,
            Response = JsonSerializer.Serialize(response, LimJson.Options)
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return response;
    }
}
