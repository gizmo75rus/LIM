using Microsoft.AspNetCore.Mvc;
using StackExchange.Redis;

namespace LIM.ConnectionManagerAdapter.Controllers;

/// <summary>
/// Контроллер health-check.
/// </summary>
[ApiController]
[Route("health/[action]")]
public class HealthController : ControllerBase
{
    private readonly IConnectionMultiplexer _redis;

    public HealthController(IConnectionMultiplexer redis)
    {
        _redis = redis;
    }

    /// <summary>
    /// Liveness probe — проверяет, что приложение запущено.
    /// </summary>
    [HttpGet]
    public IActionResult Live()
    {
        return Ok(new { Status = "Alive" });
    }

    /// <summary>
    /// Readiness probe — проверяет подключение к Redis.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Ready(CancellationToken ct = default)
    {
        try
        {
            var db = _redis.GetDatabase();
            await db.PingAsync();
            return Ok(new { Status = "Ready" });
        }
        catch
        {
            return StatusCode(503, new { Status = "NotReady", Error = "Redis unavailable" });
        }
    }
}
