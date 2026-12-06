using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace LIM.ConnectionManagerAdapter.Middleware;

/// <summary>
/// Middleware для API key аутентификации.
/// Ключ читается из заголовка X-API-Key.
/// </summary>
public class AuthMiddleware
{
    private readonly RequestDelegate _next;
    private readonly string _apiKey;
    private readonly ILogger<AuthMiddleware> _logger;

    public AuthMiddleware(
        RequestDelegate next,
        IOptions<ConnectionManagerOptions> options,
        ILogger<AuthMiddleware> logger)
    {
        _next = next;
        _apiKey = options.Value.ApiKey ?? "";
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        // Пропускаем health-check endpoints
        if (context.Request.Path.StartsWithSegments("/health"))
        {
            await _next(context);
            return;
        }

        // Пропускаем, если API key не настроен (development)
        if (string.IsNullOrWhiteSpace(_apiKey))
        {
            await _next(context);
            return;
        }

        if (context.Request.Headers.TryGetValue("X-API-Key", out var apiKey))
        {
            if (apiKey == _apiKey)
            {
                await _next(context);
                return;
            }
        }

        _logger.LogWarning("Unauthorized request from {IP} to {Path}",
            context.Connection.RemoteIpAddress, context.Request.Path);
        context.Response.StatusCode = 401;
        await context.Response.WriteAsync("Unauthorized");
    }
}

public static class AuthMiddlewareExtensions
{
    public static IApplicationBuilder UseAuthMiddleware(this IApplicationBuilder app)
        => app.UseMiddleware<AuthMiddleware>();
}
