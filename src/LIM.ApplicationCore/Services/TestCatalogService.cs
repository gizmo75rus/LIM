using LIM.ApplicationCore.BaseObjects;
using LIM.ApplicationCore.Contracts;
using LIM.ApplicationCore.Dto;
using LIM.ApplicationCore.Exceptions;
using LIM.ApplicationCore.Models;
using LIM.SharedKernel.BaseModels;
using LIM.SharedKernel.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LIM.ApplicationCore.Services;

public class TestCatalogService : AbstractService, ITestCatalogService
{
    private readonly IRepository _repository;

    public TestCatalogService(ILogger<TestCatalogService> logger, IRepository repository)
    {
        _logger = logger;
        _repository = repository;
    }

    public async Task<IEnumerable<GuidLookup>> GetLookup(int instrumentId) =>
        await _repository
            .Record<TestCatalog>()
            .Where(x => x.InstrumentId == instrumentId)
            .Select(x => new GuidLookup(x.Id, x.Name))
            .ToListAsync(_cts.Token);

    public async Task<TestCatalogDetail> GetById(Guid id)
    {
        var entity = await _repository
            .Record<TestCatalog>()
            .Include(x => x.Instrument)
            .FirstOrDefaultAsync(x => x.Id == id, _cts.Token)
            ?? throw CommonException.NotFound;

        return TestCatalogDetail.Map(entity);
    }

    public async Task<TestCatalogEntry> Create(int instrumentId, string name, string? lisTestId, string? misTestId, string? code = null, int? number = null)
    {
        _logger.LogInformation("Creating test catalog entry for instrument {InstrumentId}", instrumentId);

        var entity = new TestCatalog
        {
            InstrumentId = instrumentId,
            Name = name,
            LisTestId = lisTestId,
            MisTestId = misTestId,
            Code = code,
            Number = number
        };

        if (1 < await _repository.AddAsync(entity, _cts.Token))
            throw CommonException.FailedToSaveObject;

        _logger.LogInformation("Created test catalog entry Id: {Id}", entity.Id);

        return TestCatalogEntry.Map(entity);
    }

    public async Task Update(Guid id, string name, string? lisTestId, string? misTestId, string? code = null, int? number = null)
    {
        _logger.LogInformation("Updating test catalog entry {Id}", id);

        var entity = await _repository
            .Record<TestCatalog>()
            .FirstOrDefaultAsync(x => x.Id == id, _cts.Token)
            ?? throw CommonException.NotFound;

        entity.Name = name;
        entity.LisTestId = lisTestId;
        entity.MisTestId = misTestId;
        entity.Code = code;
        entity.Number = number;

        if (1 < await _repository.UpdateAsync(entity, _cts.Token))
            throw CommonException.FailedToSaveObject;

        _logger.LogInformation("Updated test catalog entry Id: {Id}", entity.Id);
    }

    public async Task Delete(Guid id)
    {
        _logger.LogInformation("Deleting test catalog entry {Id}", id);

        var entity = await _repository
            .Record<TestCatalog>()
            .FirstOrDefaultAsync(x => x.Id == id, _cts.Token)
            ?? throw CommonException.NotFound;

        if (1 < await _repository.DeleteAsync(entity, _cts.Token))
            throw CommonException.FailedToSaveObject;

        _logger.LogInformation("Deleted test catalog entry Id: {Id}", entity.Id);
    }
}
