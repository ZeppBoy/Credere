using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Credere.Integration.Tests.Auth;

internal static class TestTokens
{
    /// <summary>Creates a signed JWT. A negative <paramref name="expiresIn"/> gives a token that has already expired.</summary>
    internal static string Create(
        SigningCredentials signing,
        object scope,
        string audience = StaticKeyApiFactory.Audience,
        string issuer = StaticKeyApiFactory.Authority,
        TimeSpan? expiresIn = null)
    {
        var now = DateTime.UtcNow;
        var expires = now + (expiresIn ?? TimeSpan.FromMinutes(10));
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            NotBefore = now.AddHours(-1),
            IssuedAt = now.AddHours(-1),
            Expires = expires,
            SigningCredentials = signing,
            Claims = new Dictionary<string, object> { ["sub"] = "banker", ["name"] = "banker", ["scope"] = scope },
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }
}
