using System.Text.Json;
using LIM.LisAdapter.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LIM.LisAdapter.Api;

public sealed record AcceptResultsRequest(IReadOnlyList<Guid> ResultIds);

/// <summary>Выдача принятых данных; статус Pending явно обозначает отсутствие привязки.</summary>
[ApiController]
[Route("api/v1/received-results")]
public sealed class ReceivedResultsController(AdapterDbContext db, IOptions<AdapterApiOptions> options,
    TimeProvider clock) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(long after = 0, int limit = 100, CancellationToken ct = default)
    {
        if (after < 0 || limit is < 1 or > 1000) return BadRequest();
        var instruments = options.Value.AllowedInstrumentIds;
        var entries = await db.TestResults.AsNoTracking()
            .Where(x => x.Cursor > after && instruments.Contains(x.ConsumerInstrumentId))
            .OrderBy(x => x.Cursor).Take(limit).ToListAsync(ct);
        return Ok(new
        {
            NextCursor = entries.Count == 0 ? after : entries[^1].Cursor,
            Items = entries.Select(x => new
            {
                x.Id, x.Cursor, x.StoredAt, x.ProcessingState, x.AcceptedByLisAt,
                Data = JsonSerializer.Deserialize<JsonElement>(x.Payload)
            })
        });
    }

    [HttpGet("unmatched")]
    public async Task<IActionResult> GetUnmatched(long after = 0, int limit = 100, CancellationToken ct = default)
    {
        if (after < 0 || limit is < 1 or > 1000) return BadRequest();
        var instruments = options.Value.AllowedInstrumentIds;
        var entries = await db.TestResults.AsNoTracking()
            .Where(x => x.Cursor > after && instruments.Contains(x.ConsumerInstrumentId) && x.OrderId == null)
            .OrderBy(x => x.Cursor).Take(limit).ToListAsync(ct);
        return Ok(new
        {
            NextCursor = entries.Count == 0 ? after : entries[^1].Cursor,
            Items = entries.Select(x => new
            {
                x.Id, x.Cursor, x.StoredAt, x.ProcessingState, x.ConsumerInstrumentId,
                Data = JsonSerializer.Deserialize<JsonElement>(x.Payload)
            })
        });
    }

    [HttpPost("accept")]
    public async Task<IActionResult> Accept(AcceptResultsRequest request, CancellationToken ct)
    {
        if (request.ResultIds is null || request.ResultIds.Count is < 1 or > 1000) return BadRequest();
        var ids = request.ResultIds.Distinct().ToArray();
        var instruments = options.Value.AllowedInstrumentIds;
        // Единственный SQL UPDATE не заменяет время уже подтверждённых результатов.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var count = await db.TestResults.CountAsync(x => ids.Contains(x.Id) && instruments.Contains(x.ConsumerInstrumentId), ct);
        if (count != ids.Length) return NotFound();
        var now = clock.GetUtcNow();
        await db.TestResults.Where(x => ids.Contains(x.Id) && x.AcceptedByLisAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.AcceptedByLisAt, now), ct);
        await transaction.CommitAsync(ct);
        return NoContent();
    }
}
