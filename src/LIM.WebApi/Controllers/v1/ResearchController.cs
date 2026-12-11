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

}
