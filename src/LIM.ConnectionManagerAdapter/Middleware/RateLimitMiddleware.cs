using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace LIM.ConnectionManagerAdapter.Middleware;

/// <summary>
/// Middleware для rate limiting запросов.
/// Ограничивает количество запросов на IP-адрес за временное окно.
/// </summary>
public class RateLimitMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<RateLimitMiddleware> _logger;
    private readonly int _maxRequests;
    private readonly TimeSpan _window;

    // Простой in-memory счётчик: IP -> (count, windowStart)
    private readonly Dictionary<string, (int Count, DateTime WindowStart)> _requests = new();
    private readonly object _lock = new();

    public RateLimitMiddleware(
        RequestDelegate next,
        ILogger<RateLimitMiddleware> logger,
        int maxRequests = 100,
        TimeSpan? window = null)
    {
        _next = next;
        _logger = logger;
        _maxRequests = maxRequests;
        _window = window ?? TimeSpan.FromMinutes(1);
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var ip = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        var now = DateTime.UtcNow;

        if (_requests.TryGetValue(ip, out var entry))
        {
            if (now - entry.WindowStart > _window)
            {
                // Окно истекло, сбрасываем
                _requests[ip] = (1, now);
            }
            else
            {
                if (entry.Count >= _maxRequests)
                {
                    _logger.LogWarning("Rate limit exceeded for {IP}", ip);
                    context.Response.StatusCode = 429;
                    context.Response.Headers["Retry-After"] =
                        ((_window - (now - entry.WindowStart)).TotalSeconds).ToString("0");
                    await context.Response.WriteAsync("Too Many Requests");
                    return;
                }

                _requests[ip] = (entry.Count + 1, entry.WindowStart);
            }
        }
        else
        {
            _requests[ip] = (1, now);
        }

        await _next(context);
    }
}

public static class RateLimitMiddlewareExtensions
{
    public static IApplicationBuilder UseRateLimitMiddleware(this IApplicationBuilder app, int maxRequests = 100, TimeSpan? window = null)
        => app.UseMiddleware<RateLimitMiddleware>(maxRequests, window);
}
