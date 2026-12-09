using Asp.Versioning;
using LIM.ApplicationCore.Contracts;
using LIM.ApplicationCore.Dto;
using LIM.SharedKernel.BaseModels;
using LIM.WebApp.Models;
using Microsoft.AspNetCore.Mvc;

namespace LIM.WebApp.Controllers.v1;

[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[controller]")]
public class ResearchController : BaseController
{
    private readonly IResearchService _service;

    public ResearchController(IResearchService service)
    {
        _service = service;
    }

    [HttpGet("{consumerInstrumentId:guid}")]
    [ProducesResponseType(typeof(AppResponce<IEnumerable<Lookup>>), 200)]
    public async Task<IActionResult> Lookup([FromRoute] Guid consumerInstrumentId)
    {
        var lookup = await _service.GetLookup(consumerInstrumentId);
        return Ok(AppResponce<IEnumerable<Lookup>>.Ok(lookup));
    }

    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(AppResponce<ResearchDetail>), 200)]
    public async Task<IActionResult> GetById([FromRoute] int id)
    {
        var detail = await _service.GetById(id);
        return Ok(AppResponce<ResearchDetail>.Ok(detail));
    }

    [HttpPost]
    [ProducesResponseType(typeof(AppResponce<ResearchEntry>), 200)]
    public async Task<IActionResult> Create([FromBody] CreateResearchRequest request)
    {
        var entry = await _service.Create(
            request.ConsumerInstrumentId,
            request.TestId,
            request.Name,
            request.LisTestId,
            request.MisTestId,
            request.Code,
            request.Number);
        return Ok(AppResponce<ResearchEntry>.Ok(entry));
    }

    [HttpPut("{id:int}")]
    [ProducesResponseType(typeof(AppResponce), 200)]
    public async Task<IActionResult> Update(
        [FromRoute] int id,
        [FromBody] ModifyResearchRequest request)
    {
        await _service.Update(
            id,
            request.Name,
            request.LisTestId,
            request.MisTestId,
            request.Code,
            request.Number);
        return Ok(AppResponce.Ok());
    }

    [HttpDelete("{id:int}")]
    [ProducesResponseType(typeof(AppResponce), 200)]
    public async Task<IActionResult> Delete([FromRoute] int id)
    {
        await _service.Delete(id);
        return Ok(AppResponce.Ok());
    }
}
