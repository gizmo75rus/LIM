using Asp.Versioning;
using LIM.ApplicationCore.Contracts;
using LIM.ApplicationCore.Dto;
using LIM.SharedKernel.BaseModels;
using LIM.WebApp.Models;
using Microsoft.AspNetCore.Mvc;

namespace LIM.WebApp.Controllers.v1;

[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/[controller]")]
public class TestCatalogController : BaseController
{
    private readonly ITestCatalogService _service;

    public TestCatalogController(ITestCatalogService service)
    {
        _service = service;
    }

    [HttpGet("{instrumentId:int}")]
    [ProducesResponseType(typeof(AppResponce<IEnumerable<GuidLookup>>), 200)]
    public async Task<IActionResult> Lookup([FromRoute] int instrumentId)
    {
        var lookup = await _service.GetLookup(instrumentId);
        return Ok(AppResponce<IEnumerable<GuidLookup>>.Ok(lookup));
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(AppResponce<TestCatalogDetail>), 200)]
    public async Task<IActionResult> GetById([FromRoute] Guid id)
    {
        var detail = await _service.GetById(id);
        return Ok(AppResponce<TestCatalogDetail>.Ok(detail));
    }

    [HttpPost]
    [ProducesResponseType(typeof(AppResponce<TestCatalogEntry>), 200)]
    public async Task<IActionResult> Create([FromBody] CreateTestCatalogRequest request)
    {
        var entry = await _service.Create(
            request.InstrumentId,
            request.Name,
            request.LisTestId,
            request.MisTestId,
            request.Code,
            request.Number);
        return Ok(AppResponce<TestCatalogEntry>.Ok(entry));
    }

    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(AppResponce), 200)]
    public async Task<IActionResult> Update(
        [FromRoute] Guid id,
        [FromBody] ModifyTestCatalogRequest request)
    {
        await _service.Update(id, request.Name, request.LisTestId, request.MisTestId, request.Code, request.Number);
        return Ok(AppResponce.Ok());
    }

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(typeof(AppResponce), 200)]
    public async Task<IActionResult> Delete([FromRoute] Guid id)
    {
        await _service.Delete(id);
        return Ok(AppResponce.Ok());
    }
}
