using System.Text.Json;
using LIM.LisAdapter.Application;
using LIM.LisAdapter.Persistence;
using LIM.SharedKernel.Messages;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LIM.LisAdapter.Api;

[ApiController]
[Route("api/v1/instruments/{instrumentId:guid}/tests")]
public sealed class InstrumentTestsController(AdapterDbContext db, TestConfigurationService service,
    IOptions<AdapterApiOptions> options) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(Guid instrumentId, CancellationToken ct)
    {
        if (!options.Value.AllowedInstrumentIds.Contains(instrumentId)) return NotFound();
        var stored = await db.TestConfigurations.AsNoTracking().SingleOrDefaultAsync(x => x.ConsumerInstrumentId == instrumentId, ct);
        return stored is null ? StatusCode(503) : Ok(JsonSerializer.Deserialize<InstrumentTestConfiguration>(stored.Payload, JsonDefaults.Options));
    }

    [HttpPut]
    public async Task<IActionResult> Put(Guid instrumentId, UpdateInstrumentTestConfiguration request, CancellationToken ct)
    {
        if (!options.Value.AllowedInstrumentIds.Contains(instrumentId)) return NotFound();
        if (request.Version == Guid.Empty || request.Tests is null) return BadRequest();
        var id = await service.RequestAsync(instrumentId, request, ct);
        return Accepted(new { operationId = id, status = "Pending" });
    }

    [HttpGet("operations/{operationId:guid}")]
    public async Task<IActionResult> GetOperation(Guid instrumentId, Guid operationId, CancellationToken ct)
    {
        if (!options.Value.AllowedInstrumentIds.Contains(instrumentId)) return NotFound();
        var operation = await db.TestConfigurationOperations.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == operationId && x.ConsumerInstrumentId == instrumentId, ct);
        if (operation is null) return NotFound();
        return Ok(new { operation.Id, operation.Status, Response = operation.Response is null ? (JsonElement?)null : JsonSerializer.Deserialize<JsonElement>(operation.Response) });
    }
}
