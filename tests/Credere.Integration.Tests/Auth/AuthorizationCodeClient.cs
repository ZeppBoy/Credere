using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Web;
using Credere.Api.Auth;
using Microsoft.AspNetCore.WebUtilities;

namespace Credere.Integration.Tests.Auth;

/// <summary>Drives the authorization code flow with PKCE the way the web server and a browser would.</summary>
internal sealed partial class AuthorizationCodeClient(HttpClient browser)
{
    internal const string State = "state-123";

    internal string Verifier { get; } = Base64Url(RandomNumberGenerator.GetBytes(32));

    internal Uri AuthorizeUri(IEnumerable<string> scopes, bool withPkce = true)
    {
        var query = new Dictionary<string, string?>
        {
            ["client_id"] = IssuerApiFactory.ClientId,
            ["redirect_uri"] = IssuerApiFactory.RedirectUri,
            ["response_type"] = "code",
            ["scope"] = string.Join(' ', scopes),
            ["state"] = State,
        };
        if (withPkce)
        {
            query["code_challenge"] = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(Verifier)));
            query["code_challenge_method"] = "S256";
        }

        return new Uri(QueryHelpers.AddQueryString("/connect/authorize", query), UriKind.Relative);
    }

    /// <summary>Signs in at the issuer's page and returns the authorization code.</summary>
    internal async Task<string> SignInAndGetCodeAsync(string userName, string password, IEnumerable<string> scopes)
    {
        var authorize = AuthorizeUri(scopes);
        using var challenge = await browser.GetAsync(authorize);
        var loginUri = challenge.Headers.Location ?? throw new InvalidOperationException("The authorize call did not redirect to a sign-in page.");

        using var page = await browser.GetAsync(loginUri);
        var html = await page.Content.ReadAsStringAsync();
        var field = FieldName().Match(html);
        var token = FieldValue().Match(html);
        var returnUrl = ReturnUrl().Match(html).Groups[1].Value;

        using var post = await browser.PostAsync(
            new Uri("/account/login", UriKind.Relative),
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                [HttpUtility.HtmlDecode(field.Groups[1].Value)] = HttpUtility.HtmlDecode(token.Groups[1].Value),
                ["returnUrl"] = HttpUtility.HtmlDecode(returnUrl),
                ["userName"] = userName,
                ["password"] = password,
            }));
        if (post.Headers.Location is not { } next || next.OriginalString.StartsWith("/account/login", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Sign-in was refused.");
        }

        using var approved = await browser.GetAsync(next);
        var redirect = approved.Headers.Location ?? throw new InvalidOperationException("The issuer did not redirect back to the client.");
        var query = QueryHelpers.ParseQuery(redirect.Query);
        return query.TryGetValue("code", out var code) && query["state"] == State
            ? code.ToString()
            : throw new InvalidOperationException($"No code was issued: {redirect}");
    }

    internal async Task<JsonElement> ExchangeAsync(string code)
    {
        using var response = await browser.PostAsync(new Uri("/connect/token", UriKind.Relative), Form(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = IssuerApiFactory.RedirectUri,
            ["code_verifier"] = Verifier,
        }));
        return await ReadAsync(response);
    }

    internal async Task<JsonElement> RefreshAsync(string refreshToken)
    {
        using var response = await browser.PostAsync(new Uri("/connect/token", UriKind.Relative), Form(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
        }));
        return await ReadAsync(response);
    }

    internal static FormUrlEncodedContent Form(Dictionary<string, string> values)
    {
        values["client_id"] = IssuerApiFactory.ClientId;
        values["client_secret"] = IssuerApiFactory.ClientSecret;
        return new FormUrlEncodedContent(values);
    }

    internal static async Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();

    internal static IReadOnlyList<string> ScopesOf(JsonElement token) =>
        token.GetProperty("scope").GetString()!.Split(' ');

    internal static IReadOnlyList<string> RequestAll { get; } = ["openid", "profile", "offline_access", .. CredereScopes.All];

    private static string Base64Url(byte[] bytes) => WebEncoders.Base64UrlEncode(bytes);

    [GeneratedRegex("<input type=\"hidden\" name=\"([^\"]+)\" value=\"[^\"]*\">")]
    private static partial Regex FieldName();

    [GeneratedRegex("<input type=\"hidden\" name=\"[^\"]+\" value=\"([^\"]*)\">")]
    private static partial Regex FieldValue();

    [GeneratedRegex("name=\"returnUrl\" value=\"([^\"]*)\"")]
    private static partial Regex ReturnUrl();
}
