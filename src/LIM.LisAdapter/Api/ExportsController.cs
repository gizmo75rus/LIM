using System.Text.Json;
using LIM.LisAdapter.Application;
using LIM.LisAdapter.Persistence;
using LIM.SharedKernel.Messages;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LIM.LisAdapter.Api;

[ApiController]
[Route("api/v1/exports")]
public sealed class ExportsController(AdapterDbContext db, IOptions<AdapterApiOptions> options, TimeProvider clock) : ControllerBase
{
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Put(Guid id, ExportResultData request, CancellationToken ct)
    {
        if (request.SchemaVersion != 1 || id == Guid.Empty || id != request.Id || request.ConsumerInstrumentId == Guid.Empty ||
            string.IsNullOrWhiteSpace(request.Barcode) || string.IsNullOrWhiteSpace(request.InstrumentTestCode) || request.Value == null ||
            request.Value.RawValue == null && request.Value.NumericValue == null)
            return BadRequest();
        if (!options.Value.AllowedInstrumentIds.Contains(request.ConsumerInstrumentId)) return StatusCode(403);
        var payload = JsonSerializer.Serialize(request, JsonDefaults.Options);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await DatabaseLock.AcquireAsync(db, "export:" + id, ct);
        var existing = await db.Outbox.FindAsync(new object[] { id }, ct);
        if (existing != null)
        {
            if (existing.Kind != nameof(ExportResultData) || existing.Payload != payload) return Conflict();
            return Ok(new { request.Id, IsReplay = true });
        }
        db.Outbox.Add(new OutboxMessage { Id = id, Kind = nameof(ExportResultData), Payload = payload, CreatedAt = clock.GetUtcNow() });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Accepted(new { request.Id, IsReplay = false });
    }
}
