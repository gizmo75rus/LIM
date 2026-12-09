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

public class ResearchService : AbstractService, IResearchService
{
    private readonly IRepository _repository;

    public ResearchService(ILogger<ResearchService> logger, IRepository repository)
    {
        _logger = logger;
        _repository = repository;
    }

    public async Task<IEnumerable<LIM.SharedKernel.BaseModels.Lookup>> GetLookup(Guid consumerInstrumentId)
    {
        var researchs = await _repository.Record<Research>()
            .Where(r => r.ConsumerInstrumentId == consumerInstrumentId)
            .Select(r => new LIM.SharedKernel.BaseModels.Lookup(r.Id, r.Name ?? string.Empty))
            .ToListAsync(_cts.Token);

        return researchs;
    }

    public async Task<ResearchDetail> GetById(int id)
    {
        var research = await _repository.Record<Research>()
            .Include(r => r.ConsumerDevice)
            .Include(r => r.TestCatalog)
            .FirstOrDefaultAsync(r => r.Id == id, _cts.Token);

        if (research is null)
            throw CommonException.NotFound;

        return ResearchDetail.Map(research);
    }

    public async Task<ResearchEntry> Create(
        Guid consumerInstrumentId,
        Guid testId,
        string name,
        string? lisTestId = null,
        string? misTestId = null,
        string? code = null,
        int? number = null)
    {
        // Validate ConsumerInstrument exists
        if (!await _repository.Record<ConsumerInstrument>()
            .AnyAsync(r => r.Id == consumerInstrumentId, _cts.Token))
            throw CommonException.NotFound;

        // Validate TestCatalog exists
        if (!await _repository.Record<TestCatalog>()
            .AnyAsync(r => r.Id == testId, _cts.Token))
            throw CommonException.NotFound;

        var research = new Research
        {
            ConsumerInstrumentId = consumerInstrumentId,
            TestId = testId,
            Name = name,
            LisTestId = lisTestId,
            MisTestId = misTestId,
            Code = code,
            Number = number
        };

        if (1 < await _repository.AddAsync(research, _cts.Token))
            throw CommonException.FailedToSaveObject;

        _logger.LogInformation("Research created: Id='{Id}', ConsumerInstrumentId='{ConsumerInstrumentId}', TestId='{TestId}'",
            research.Id, consumerInstrumentId, testId);

        return ResearchEntry.Map(research);
    }

    public async Task Update(
        int id,
        string name,
        string? lisTestId = null,
        string? misTestId = null,
        string? code = null,
        int? number = null)
    {
        var research = await _repository.Record<Research>()
            .FirstOrDefaultAsync(r => r.Id == id, _cts.Token);

        if (research is null)
            throw CommonException.NotFound;

        research.Name = name;
        research.LisTestId = lisTestId;
        research.MisTestId = misTestId;
        research.Code = code;
        research.Number = number;

        if (1 < await _repository.UpdateAsync(research, _cts.Token))
            throw CommonException.FailedToSaveObject;

        _logger.LogInformation("Research updated: Id='{Id}'", id);
    }

    public async Task Delete(int id)
    {
        var research = await _repository.Record<Research>()
            .FirstOrDefaultAsync(r => r.Id == id, _cts.Token);

        if (research is null)
            throw CommonException.NotFound;

        if (1 < await _repository.DeleteAsync(research, _cts.Token))
            throw CommonException.FailedToSaveObject;

        _logger.LogInformation("Research deleted: Id='{Id}'", id);
    }
}
