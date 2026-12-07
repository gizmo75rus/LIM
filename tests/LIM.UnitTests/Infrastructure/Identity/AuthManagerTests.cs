using System.Security.Claims;
using LIM.Infrastructure.Identity;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace LIM.UnitTests.Infrastructure.Identity;

[Trait("Category", "Unit")]
public sealed class AuthManagerTests
{
    [Fact]
    public async Task GenerateToken_DefaultAspNetCoreTokenHandler_ValidatesSignatureAndClaims()
    {
        var token = AuthManager.GenerateToken(new List<Claim> { new("sub", "migration-test") });
        var handler = new JsonWebTokenHandler();

        var result = await handler.ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = AuthManager.GetSymmetricSecurityKey(),
            ValidateLifetime = true,
            // This test validates the signing/handler compatibility; issuer/audience policy is configured by WebApi.
            ValidateIssuer = false,
            ValidateAudience = false
        });

        Assert.True(result.IsValid, result.Exception?.Message);
        Assert.Equal("migration-test", result.ClaimsIdentity.FindFirst("sub")?.Value);
    }
}
