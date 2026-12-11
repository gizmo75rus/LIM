using Asp.Versioning;
using LIM.ApplicationCore.Models;
using LIM.Infrastructure.Data;
using LIM.SharedKernel.Messages;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LIM.WebApp.Controllers.v1;

/// <summary>Конфигурация тестов конкретного установленного прибора.</summary>
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/instruments/{instrumentId:guid}/tests")]
public sealed class InstrumentTestsController(AppDbContext db) : BaseController
{
    [HttpGet]
    public async Task<IActionResult> Get(Guid instrumentId, CancellationToken ct)
    {
        var instrument = await db.ConsumerInstruments.AsNoTracking()
            .Include(x => x.Researchs).FirstOrDefaultAsync(x => x.Id == instrumentId, ct);
        return instrument is null ? NotFound() : Ok(ToConfiguration(instrument));
    }

    [HttpPut]
    public async Task<IActionResult> Put(Guid instrumentId, UpdateInstrumentTestConfiguration request, CancellationToken ct)
    {
        if (request.Tests is null || request.Version == Guid.Empty ||
            request.Tests.Any(x => x is null || x.TestId == Guid.Empty || string.IsNullOrWhiteSpace(x.Name) ||
                x.Name.Length > 250 || x.InstrumentTestCode?.Length > 10 || x.LisTestId?.Length > 50 || x.MisTestId?.Length > 50 ||
                x.IsEnabled && string.IsNullOrWhiteSpace(x.InstrumentTestCode)) ||
            request.Tests.Select(x => x.TestId).Distinct().Count() != request.Tests.Count)
            return BadRequest();

        var instrument = await db.ConsumerInstruments.Include(x => x.Researchs)
            .FirstOrDefaultAsync(x => x.Id == instrumentId, ct);
        if (instrument is null) return NotFound();
        if (instrument.TestConfigurationVersion != request.Version) return Conflict();

        var testIds = request.Tests.Select(x => x.TestId).ToArray();
        var validIds = await db.TestCatalogs.Where(x => x.InstrumentId == instrument.InstrumentId && testIds.Contains(x.Id))
            .Select(x => x.Id).ToListAsync(ct);
        if (validIds.Count != testIds.Length) return BadRequest("Тест не принадлежит модели прибора.");

        var existing = instrument.Researchs ??= new HashSet<Research>();
        foreach (var research in existing.Where(x => !testIds.Contains(x.TestId))) research.IsEnabled = false;
        foreach (var item in request.Tests)
        {
            var research = existing.SingleOrDefault(x => x.TestId == item.TestId);
            if (research is null)
            {
                research = new Research { ConsumerInstrumentId = instrumentId, TestId = item.TestId };
                existing.Add(research);
                db.Researches.Add(research);
            }
            research.Name = item.Name;
            research.Code = item.InstrumentTestCode;
            research.Number = item.InstrumentAssayNumber;
            research.LisTestId = item.LisTestId;
            research.MisTestId = item.MisTestId;
            research.IsEnabled = item.IsEnabled;
        }
        instrument.TestConfigurationVersion = Guid.NewGuid();
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflict(); }
        return Ok(ToConfiguration(instrument));
    }

    private static InstrumentTestConfiguration ToConfiguration(ConsumerInstrument instrument) =>
        new(instrument.Id, instrument.TestConfigurationVersion, (instrument.Researchs ?? [])
            .OrderBy(x => x.TestId).Select(x => new InstrumentTestConfigurationItem(x.TestId,
                x.Name ?? string.Empty, x.Code, x.Number, x.LisTestId, x.MisTestId, x.IsEnabled)).ToArray());
}
