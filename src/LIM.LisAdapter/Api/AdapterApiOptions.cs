using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace LIM.LisAdapter.Api;

/// <summary>Первый вариант: один источник ЛИС на экземпляр адаптера.</summary>
public sealed class AdapterApiOptions
{
    public string SourceId { get; set; } = "";
    public string ApiKey { get; set; } = "";
    public Guid[] AllowedInstrumentIds { get; set; } = Array.Empty<Guid>();
    /// <summary>Количество календарных месяцев уникальности штрихкода.</summary>
    public int BarcodeUniquenessMonths { get; set; } = 1;
    /// <summary>Дополнительные дни после календарных месяцев.</summary>
    public int BarcodeUniquenessAdditionalDays { get; set; }
}

public sealed class ApiKeyMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, IOptions<AdapterApiOptions> options)
    {
        if (context.Request.Path == "/health/live") { await next(context); return; }
        var expected = SHA256.HashData(Encoding.UTF8.GetBytes(options.Value.ApiKey));
        var supplied = SHA256.HashData(Encoding.UTF8.GetBytes(context.Request.Headers["X-Api-Key"].ToString()));
        if (!CryptographicOperations.FixedTimeEquals(expected, supplied))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }
        await next(context);
    }
}
