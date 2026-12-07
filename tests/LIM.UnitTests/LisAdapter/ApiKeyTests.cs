using LIM.LisAdapter.Api;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace LIM.UnitTests.LisAdapter;

[Trait("Category", "Unit")]
public sealed class ApiKeyTests
{
    [Theory]
    [InlineData("", 401, false)]
    [InlineData("wrong", 401, false)]
    [InlineData("test-api-key-for-adapter-at-least-32-chars", 200, true)]
    public async Task Api_RequiresConfiguredKey(string key, int expectedStatus, bool expectedCalled)
    {
        var called = false;
        var middleware = new ApiKeyMiddleware(_ => { called = true; return Task.CompletedTask; });
        var context = new DefaultHttpContext();
        context.Request.Path = "/api/v1/orders";
        context.Request.Headers["X-Api-Key"] = key;
        await middleware.InvokeAsync(context, Options.Create(new AdapterApiOptions
        {
            ApiKey = "test-api-key-for-adapter-at-least-32-chars"
        }));
        Assert.Equal(expectedStatus, context.Response.StatusCode);
        Assert.Equal(expectedCalled, called);
    }
}
