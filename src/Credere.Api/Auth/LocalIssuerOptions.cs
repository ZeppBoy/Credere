namespace Credere.Api.Auth;

/// <summary>The <c>Authentication:LocalIssuer</c> section. Secrets come from the environment, never from source.</summary>
public sealed class LocalIssuerOptions
{
    /// <summary>Turns the issuer on. Default <see langword="false"/>; <c>true</c> only in development settings.</summary>
    public bool Enabled { get; init; }

    /// <summary>The issuer, which is the API's own HTTPS base URL, for example <c>https://localhost:5001/</c>.</summary>
    public string? Issuer { get; init; }

    /// <summary>The confidential client held by the web server.</summary>
    public string ClientId { get; init; } = "credere-banker";

    /// <summary>The client secret (<c>Authentication__LocalIssuer__ClientSecret</c>).</summary>
    public string? ClientSecret { get; init; }

    /// <summary>The allowed redirect URIs of the client.</summary>
    public IReadOnlyList<string> RedirectUris { get; init; } = [];

    /// <summary>The allowed post-logout redirect URIs of the client.</summary>
    public IReadOnlyList<string> PostLogoutRedirectUris { get; init; } = [];

    /// <summary>The demo user passwords by user name (<c>Authentication__LocalIssuer__Users__banker__Password</c>).</summary>
    public IReadOnlyDictionary<string, DemoUserOptions> Users { get; init; } = new Dictionary<string, DemoUserOptions>();
}
