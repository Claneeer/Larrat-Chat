using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Larrat.Core.Entities;
using Larrat.Core.Services;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Larrat.Tests;

public class TokenServiceTests
{
    private static TokenService CreateService()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["JwtSettings:SecretKey"] = "TestJwtSecretKey_MustBeAtLeast32CharactersLong!",
                ["JwtSettings:Issuer"] = "LarratTest",
                ["JwtSettings:Audience"] = "LarratTest",
                ["JwtSettings:AccessTokenExpiryMinutes"] = "60"
            })
            .Build();

        return new TokenService(config);
    }

    [Fact]
    public void GenerateAccessToken_ContainsBothSubAndNameIdentifierClaims()
    {
        var service = CreateService();
        var user = new ApplicationUser
        {
            Id = "user-42",
            Email = "dev@larrat.local",
            DisplayName = "Dev User"
        };

        var tokenStr = service.GenerateAccessToken(user, new[] { "User" });
        var handler = new JwtSecurityTokenHandler();
        var jwt = handler.ReadJwtToken(tokenStr);

        Assert.Contains(jwt.Claims, c => c.Type == JwtRegisteredClaimNames.Sub && c.Value == "user-42");
        Assert.Contains(jwt.Claims, c => c.Type == ClaimTypes.NameIdentifier && c.Value == "user-42");
        Assert.Contains(jwt.Claims, c => c.Type == "displayName" && c.Value == "Dev User");
    }

    [Fact]
    public void GetPrincipalFromExpiredToken_ValidatesSignatureAndReturnsPrincipal()
    {
        var service = CreateService();
        var user = new ApplicationUser { Id = "user-99", Email = "a@b.com", DisplayName = "A" };
        var token = service.GenerateAccessToken(user, new[] { "User" });

        var principal = service.GetPrincipalFromExpiredToken(token);

        Assert.NotNull(principal);
        Assert.Equal("user-99", principal!.FindFirstValue(ClaimTypes.NameIdentifier));
    }

    [Fact]
    public void HashRefreshToken_IsDeterministicAndNotPlainText()
    {
        var service = CreateService();
        var raw = service.GenerateRefreshToken();
        var hash1 = service.HashRefreshToken(raw);
        var hash2 = service.HashRefreshToken(raw);

        Assert.Equal(hash1, hash2);
        Assert.NotEqual(raw, hash1);
        Assert.Equal(64, hash1.Length);
    }
}
