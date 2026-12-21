namespace Credere.Api.Auth;

/// <summary>The start-up rules for <see cref="AuthenticationOptions"/>. A host that fails them does not start.</summary>
public static class AuthenticationOptionsValidation
{
    /// <summary>
    /// Requires an HTTPS authority, or an enabled local issuer with an HTTPS issuer, a client secret and a redirect URI.
    /// </summary>
    /// <param name="options">The options to check.</param>
    /// <returns><see langword="true"/> when the host may start.</returns>
    public static bool IsValid(AuthenticationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.Audience))
        {
            return false;
        }

        var issuer = options.LocalIssuer;
        if (!issuer.Enabled)
        {
            return IsHttps(options.Authority);
        }

        return IsHttps(issuer.Issuer)
            && !string.IsNullOrWhiteSpace(issuer.ClientId)
            && !string.IsNullOrWhiteSpace(issuer.ClientSecret)
            && issuer.RedirectUris.Count > 0;
    }

    private static bool IsHttps(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;
}
