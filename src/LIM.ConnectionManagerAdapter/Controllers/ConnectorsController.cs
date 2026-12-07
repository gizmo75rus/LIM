using LIM.ConnectionManagerAdapter.Models;
using LIM.ConnectionManagerAdapter.Services;
using Microsoft.AspNetCore.Mvc;

namespace LIM.ConnectionManagerAdapter.Controllers;

/// <summary>
/// REST-контроллер для управления коннекторами.
/// </summary>
[ApiController]
[Route("api/v1/[controller]")]
public class ConnectorsController : ControllerBase
{
    private readonly CommandPublisher _commandPublisher;
    private readonly IdempotencyService _idempotency;
    private readonly InstrumentStatusCache _statusCache;
    private readonly ILogger<ConnectorsController> _logger;

    public ConnectorsController(
        CommandPublisher commandPublisher,
        IdempotencyService idempotency,
        InstrumentStatusCache statusCache,
        ILogger<ConnectorsController> logger)
    {
        _commandPublisher = commandPublisher;
        _idempotency = idempotency;
        _statusCache = statusCache;
        _logger = logger;
    }

    /// <summary>
    /// Применяет конфигурацию коннектора.
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> ApplyConfiguration(
        [FromBody] ConnectorConfigurationDto request,
        CancellationToken ct)
    {
        if (request == null)
            return Problem(detail: "Request body is required.", statusCode: 400);

        if (string.IsNullOrWhiteSpace(request.IdempotencyKey))
            return Problem(detail: "IdempotencyKey is required.", statusCode: 400);

        if (request.Instrument == null)
            return Problem(detail: "Instrument configuration is required.", statusCode: 400);

        // Проверяем idempotency кэш
        var cached = await _idempotency.GetResponseAsync(request.IdempotencyKey, ct);
        if (cached != null)
            return Ok(cached);

        // Публикуем команду
        await _commandPublisher.PublishApplyConfigurationAsync(request.Instrument, request.IdempotencyKey, ct);

        var response = new
        {
            accepted = true,
            idempotencyKey = request.IdempotencyKey,
            message = "Configuration accepted for processing"
        };

        // Кэшируем ответ
        await _idempotency.CacheResponseAsync(request.IdempotencyKey, response, ct);

        return Accepted(response);
    }

    /// <summary>
    /// Удаляет коннектор.
    /// </summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> RemoveInstrument(
        Guid id,
        [FromQuery] string? idempotencyKey = null,
        CancellationToken ct = default)
    {
        var key = idempotencyKey ?? Guid.NewGuid().ToString("N");

        // Проверяем idempotency кэш
        var cached = await _idempotency.GetResponseAsync(key, ct);
        if (cached != null)
            return Ok(cached);

        // Публикуем команду
        await _commandPublisher.PublishRemoveInstrumentAsync(id, key, ct);

        var response = new
        {
            accepted = true,
            idempotencyKey = key,
            message = "Instrument removal accepted for processing"
        };

        await _idempotency.CacheResponseAsync(key, response, ct);

        return Accepted(response);
    }

    /// <summary>
    /// Перезапускает коннектор.
    /// </summary>
    [HttpPost("{id:guid}/restart")]
    public async Task<IActionResult> RestartInstrument(
        Guid id,
        [FromQuery] string? idempotencyKey = null,
        CancellationToken ct = default)
    {
        var key = idempotencyKey ?? Guid.NewGuid().ToString("N");

        // Проверяем idempotency кэш
        var cached = await _idempotency.GetResponseAsync(key, ct);
        if (cached != null)
            return Ok(cached);

        // Публикуем команду
        await _commandPublisher.PublishRestartInstrumentAsync(id, key, ct);

        var response = new
        {
            accepted = true,
            idempotencyKey = key,
            message = "Instrument restart accepted for processing"
        };

        await _idempotency.CacheResponseAsync(key, response, ct);

        return Accepted(response);
    }

    /// <summary>
    /// Возвращает список всех коннекторов из кэша.
    /// </summary>
    [HttpGet]
    public IActionResult ListConnectors()
    {
        var instruments = _statusCache.GetAll();
        return Ok(instruments);
    }

    /// <summary>
    /// Возвращает статус конкретного коннектора из кэша.
    /// </summary>
    [HttpGet("{id:guid}")]
    public IActionResult GetConnector(Guid id)
    {
        var status = _statusCache.Get(id);
        if (status == null)
            return NotFound(new { error = $"Instrument {id} not found" });

        return Ok(status);
    }
}
