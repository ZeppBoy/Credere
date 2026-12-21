using System.Collections.Immutable;
using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Credere.Api.Auth.LocalIssuer;

/// <summary>
/// The development issuer's authorization, token, sign-out and sign-in endpoints. OpenIddict validates the
/// protocol messages; these handlers only decide who the user is and which scopes they hold.
/// </summary>
internal static class LocalIssuerEndpoints
{
    internal static void Map(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapMethods(
            "/connect/authorize",
            [HttpMethods.Get, HttpMethods.Post],
            (HttpContext context, IOptions<AuthenticationOptions> options) => AuthorizeAsync(context, options))
            .ExcludeFromDescription();
        endpoints.MapPost("/connect/token", (HttpContext context, IOptions<AuthenticationOptions> options) => ExchangeAsync(context, options))
            .ExcludeFromDescription();
        Func<HttpContext, Task<IResult>> logout = LogoutAsync;
        endpoints.MapMethods("/connect/logout", [HttpMethods.Get, HttpMethods.Post], logout).ExcludeFromDescription();
        endpoints.MapGet(
            LocalIssuerCookie.LoginPath,
            (HttpContext context, IAntiforgery antiforgery, string? returnUrl, bool? failed) => ShowLogin(context, antiforgery, returnUrl, failed == true))
            .ExcludeFromDescription();
        endpoints.MapPost(
            LocalIssuerCookie.LoginPath,
            (HttpContext context, IAntiforgery antiforgery, IOptions<AuthenticationOptions> options) => SignInAsync(context, antiforgery, options))
            .DisableAntiforgery()
            .ExcludeFromDescription();
    }

    private static async Task<IResult> AuthorizeAsync(HttpContext context, IOptions<AuthenticationOptions> options)
    {
        var request = context.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("The OpenID Connect request cannot be retrieved.");

        var cookie = await context.AuthenticateAsync(LocalIssuerCookie.Scheme).ConfigureAwait(false);
        if (!cookie.Succeeded || cookie.Principal?.Identity?.Name is not { } userName)
        {
            return Results.Challenge(
                new AuthenticationProperties { RedirectUri = context.Request.PathBase + context.Request.Path + context.Request.QueryString },
                [LocalIssuerCookie.Scheme]);
        }

        var allowed = DemoIdentities.ScopesOf(userName);
        if (allowed is null)
        {
            return Results.Forbid(properties: null, [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
        }

        return Results.SignIn(BuildPrincipal(userName, request.GetScopes(), allowed, options.Value.Audience), properties: null, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    private static async Task<IResult> ExchangeAsync(HttpContext context, IOptions<AuthenticationOptions> options)
    {
        var request = context.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("The OpenID Connect request cannot be retrieved.");
        if (!request.IsAuthorizationCodeGrantType() && !request.IsRefreshTokenGrantType())
        {
            throw new InvalidOperationException("The specified grant type is not supported.");
        }

        var result = await context.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme).ConfigureAwait(false);
        var userName = result.Principal?.GetClaim(Claims.Subject);
        var allowed = DemoIdentities.ScopesOf(userName);
        if (userName is null || allowed is null)
        {
            // A refresh token for a user that no longer exists is not honoured.
            return Results.Forbid(
                new AuthenticationProperties(new Dictionary<string, string?>
                {
                    [OpenIddictServerAspNetCoreConstants.Properties.Error] = Errors.InvalidGrant,
                    [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = "The token is no longer valid.",
                }),
                [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
        }

        // Rebuild from the identity store of record so a changed scope set takes effect on refresh, never widens a grant.
        var granted = result.Principal!.GetScopes();
        return Results.SignIn(BuildPrincipal(userName, granted, allowed, options.Value.Audience), properties: null, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    private static async Task<IResult> LogoutAsync(HttpContext context)
    {
        await context.SignOutAsync(LocalIssuerCookie.Scheme).ConfigureAwait(false);
        return Results.SignOut(
            new AuthenticationProperties { RedirectUri = "/" },
            [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
    }

    private static IResult ShowLogin(HttpContext context, IAntiforgery antiforgery, string? returnUrl, bool failed)
    {
        var tokens = antiforgery.GetAndStoreTokens(context);
        var error = failed ? "<p role=\"alert\">The user name or password is wrong.</p>" : string.Empty;
        var html = $"""
            <!doctype html>
            <html lang="en"><head><meta charset="utf-8"><title>Credere sign-in (development)</title></head>
            <body>
            <h1>Credere sign-in</h1>
            <p>Development issuer. Demo users: {WebUtility.HtmlEncode(string.Join(", ", DemoIdentities.Names))}.</p>
            {error}
            <form method="post" action="{LocalIssuerCookie.LoginPath}">
              <input type="hidden" name="{WebUtility.HtmlEncode(tokens.FormFieldName)}" value="{WebUtility.HtmlEncode(tokens.RequestToken)}">
              <input type="hidden" name="returnUrl" value="{WebUtility.HtmlEncode(returnUrl ?? "/")}">
              <label>User name <input name="userName" autocomplete="username" required></label>
              <label>Password <input name="password" type="password" autocomplete="current-password" required></label>
              <button type="submit">Sign in</button>
            </form>
            </body></html>
            """;
        context.Response.Headers.CacheControl = "no-store";
        return Results.Content(html, "text/html");
    }

    private static async Task<IResult> SignInAsync(HttpContext context, IAntiforgery antiforgery, IOptions<AuthenticationOptions> options)
    {
        try
        {
            await antiforgery.ValidateRequestAsync(context).ConfigureAwait(false);
        }
        catch (AntiforgeryValidationException)
        {
            // A forged or stale form is a client error, not a server fault.
            return Results.BadRequest();
        }

        var form = await context.Request.ReadFormAsync().ConfigureAwait(false);
        string userName = form["userName"].ToString();
        string password = form["password"].ToString();
        string returnUrl = form["returnUrl"].ToString();
        var target = IsLocal(returnUrl) ? returnUrl : "/";

        var users = options.Value.LocalIssuer.Users;
        var known = DemoIdentities.ScopesOf(userName) is not null;
        users.TryGetValue(userName, out var configured);
        if (!known || !PasswordCheck.Matches(configured?.Password, password))
        {
            return Results.Redirect($"{LocalIssuerCookie.LoginPath}?failed=true&returnUrl={Uri.EscapeDataString(target)}");
        }

        var identity = new ClaimsIdentity(LocalIssuerCookie.Scheme, ClaimTypes.Name, ClaimTypes.Role);
        identity.AddClaim(new Claim(ClaimTypes.Name, userName));
        await context.SignInAsync(LocalIssuerCookie.Scheme, new ClaimsPrincipal(identity)).ConfigureAwait(false);
        return Results.LocalRedirect(target);
    }

    private static bool IsLocal(string url) =>
        url.Length > 1 && url[0] == '/' && url[1] != '/' && url[1] != '\\';

    private static ClaimsPrincipal BuildPrincipal(
        string userName, IEnumerable<string> requested, IReadOnlyList<string> allowed, string audience)
    {
        var identity = new ClaimsIdentity(
            OpenIddictServerAspNetCoreDefaults.AuthenticationScheme, Claims.Name, Claims.Role);
        identity.SetClaim(Claims.Subject, userName).SetClaim(Claims.Name, userName);

        var principal = new ClaimsPrincipal(identity);
        var permitted = LocalIssuerSeeder.PlatformScopes.Concat(allowed).ToHashSet(StringComparer.Ordinal);
        principal.SetScopes(requested.Where(permitted.Contains).ToImmutableArray());
        principal.SetResources(audience);
        principal.SetDestinations(claim => claim.Type switch
        {
            Claims.Subject or Claims.Name => [Destinations.AccessToken, Destinations.IdentityToken],
            _ => [Destinations.AccessToken],
        });
        return principal;
    }
}
