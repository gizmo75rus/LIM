using System.Text.Json;
using LIM.LisAdapter.Application;
using LIM.LisAdapter.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LIM.LisAdapter.Api;

[ApiController]
[Route("api/v1/orders")]
public sealed class OrdersController(OrderService orders, AdapterDbContext db,
    IOptions<AdapterApiOptions> options) : ControllerBase
{
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Put(Guid id, SubmitOrderRequest request, CancellationToken ct)
    {
        var errors = OrderValidation.Validate(request);
        if (request.Order is not null && request.Order.Id != id) errors = errors.Append("Id маршрута и задания должны совпадать.").ToArray();
        if (errors.Count > 0 || request.Order is null) return BadRequest(new ProblemDetails { Title = "Некорректное задание", Detail = string.Join(" ", errors) });
        if (!options.Value.AllowedInstrumentIds.Contains(request.Order.ConsumerInstrumentId)) return StatusCode(403);
        try
        {
            return Ok(await orders.SubmitAsync(options.Value.SourceId, request, ct));
        }
        catch (OrderConflictException exception)
        {
            return Conflict(new ProblemDetails { Title = "Конфликт версии задания", Detail = exception.Message });
        }
        catch (OrderMappingException exception)
        {
            return StatusCode(exception.Unavailable ? 503 : 422,
                new ProblemDetails { Title = "Не удалось сопоставить тест задания", Detail = exception.Message });
        }
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        var source = options.Value.SourceId;
        var instruments = options.Value.AllowedInstrumentIds;
        var entry = await db.Orders.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.SourceId == source, ct);
        if (entry is null) return NotFound();
        var order = JsonSerializer.Deserialize<SharedKernel.Messages.OrderData>(entry.Payload, JsonDefaults.Options)!;
        if (!instruments.Contains(order.ConsumerInstrumentId)) return NotFound();
        return Ok(new { entry.Version, entry.IsCancelled, entry.IsCompleted, Order = order });
    }
}
