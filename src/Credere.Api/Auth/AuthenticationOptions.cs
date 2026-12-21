namespace Credere.Api.Auth;

/// <summary>The <c>Authentication</c> configuration section (ADR-0014).</summary>
public sealed class AuthenticationOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "Authentication";

    /// <summary>The authority of an external OIDC provider. Ignored while the local issuer is enabled.</summary>
    public string? Authority { get; init; }

    /// <summary>The audience that access tokens must carry.</summary>
    public string Audience { get; init; } = "credere-api";

    /// <summary>The development-only issuer hosted inside this API.</summary>
    public LocalIssuerOptions LocalIssuer { get; init; } = new();

    /// <summary>The authority that the bearer handler uses for discovery.</summary>
    internal string? EffectiveAuthority => LocalIssuer.Enabled ? LocalIssuer.Issuer : Authority;
}
