using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Credere.Api.Auth;
using FluentAssertions;
using Microsoft.IdentityModel.JsonWebTokens;
using Xunit;

namespace Credere.Integration.Tests.Auth;

/// <summary>
/// The development issuer against a real SQL Server identity schema, and the API accepting what it issues
/// (ADR-0014, D1): authorization code with PKCE only, a confidential client, three demo identities with fixed scopes,
/// 15-minute access tokens for the <c>credere-api</c> audience and rotating refresh tokens.
/// </summary>
public sealed class LocalIssuerTests(IssuerApiFactory factory) : IClassFixture<IssuerApiFactory>
{
    private static readonly string[] Reads = [CredereScopes.ApplicationsRead, CredereScopes.LoansRead, CredereScopes.DocumentsRead];

    [Fact]
    public async Task Discovery_AdvertisesCodeFlowWithPkceOnly()
    {
        using var browser = factory.CreateBrowser();

        using var response = await browser.GetAsync(new Uri("/.well-known/openid-configuration", UriKind.Relative));
        var document = await AuthorizationCodeClient.ReadAsync(response);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        document.GetProperty("issuer").GetString().Should().Be(IssuerApiFactory.Issuer);
        Strings(document, "code_challenge_methods_supported").Should().Equal("S256");
        Strings(document, "grant_types_supported").Should().BeEquivalentTo("authorization_code", "refresh_token");
        Strings(document, "response_types_supported").Should().Equal("code");
        Strings(document, "scopes_supported").Should().Contain(CredereScopes.All);

        using var keys = await browser.GetAsync(new Uri(document.GetProperty("jwks_uri").GetString()!));
        keys.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Authorize_WithoutACodeChallenge_IsRefused()
    {
        using var browser = factory.CreateBrowser();

        using var response = await browser.GetAsync(new AuthorizationCodeClient(browser).AuthorizeUri(["openid"], withPkce: false));

        var redirected = response.Headers.Location?.OriginalString ?? await response.Content.ReadAsStringAsync();
        redirected.Should().Contain("invalid_request");
    }

    [Fact]
    public async Task Authorize_UnknownRedirectUri_IsNotFollowed()
    {
        using var browser = factory.CreateBrowser();
        var uri = new Uri(
            "/connect/authorize?client_id=credere-banker&response_type=code&scope=openid&code_challenge=abc&code_challenge_method=S256" +
            "&redirect_uri=https%3A%2F%2Fevil.example%2Fcb",
            UriKind.Relative);

        using var response = await browser.GetAsync(uri);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Headers.Location.Should().BeNull();
    }

    [Theory]
    [InlineData(DemoIdentities.Banker, "wrong")]
    [InlineData("nobody", "banker-test-password")]
    [InlineData(DemoIdentities.Viewer, "")]
    public async Task SignIn_WrongCredentials_ReturnsToTheSignInPage(string userName, string password)
    {
        using var browser = factory.CreateBrowser();
        var client = new AuthorizationCodeClient(browser);

        var act = () => client.SignInAndGetCodeAsync(userName, password, ["openid"]);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("Sign-in was refused.");
    }

    [Fact]
    public async Task SignIn_WithoutAnAntiforgeryToken_IsRejected()
    {
        using var browser = factory.CreateBrowser();

        using var response = await browser.PostAsync(
            new Uri("/account/login", UriKind.Relative),
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["userName"] = DemoIdentities.Banker,
                ["password"] = IssuerApiFactory.Passwords[DemoIdentities.Banker],
                ["returnUrl"] = "/",
            }));

        response.StatusCode.Should().NotBe(HttpStatusCode.Redirect);
        response.Headers.Contains("Set-Cookie").Should().BeFalse();
    }

    [Theory]
    [InlineData(DemoIdentities.Banker)]
    [InlineData(DemoIdentities.Treasury)]
    [InlineData(DemoIdentities.Viewer)]
    public async Task Token_DemoIdentity_GetsOnlyItsOwnScopes(string userName)
    {
        var token = await GetTokensAsync(userName);

        var expected = DemoIdentities.ScopesOf(userName)!;
        AuthorizationCodeClient.ScopesOf(token).Where(scope => scope.StartsWith("credere.", StringComparison.Ordinal))
            .Should().BeEquivalentTo(expected);
        AuthorizationCodeClient.ScopesOf(token).Should().Contain("openid");
        token.GetProperty("token_type").GetString().Should().Be("Bearer");
        token.GetProperty("refresh_token").GetString().Should().NotBeNullOrEmpty();
        token.GetProperty("expires_in").GetInt32().Should().BeInRange(890, 900);
    }

    [Fact]
    public async Task Token_AccessToken_IsAPlainJwtForTheApiAudience()
    {
        var token = await GetTokensAsync(DemoIdentities.Banker);

        var jwt = new JsonWebTokenHandler().ReadJsonWebToken(token.GetProperty("access_token").GetString());

        jwt.Issuer.Should().Be(IssuerApiFactory.Issuer);
        jwt.Audiences.Should().Equal("credere-api");
        jwt.Subject.Should().Be(DemoIdentities.Banker);
        (jwt.ValidTo - jwt.IssuedAt).Should().Be(TimeSpan.FromMinutes(15));
    }

    [Fact]
    public async Task Api_AcceptsWhatTheIssuerIssued_AndEnforcesTheDemoScopes()
    {
        var banker = await BearerAsync(DemoIdentities.Banker);
        var treasury = await BearerAsync(DemoIdentities.Treasury);
        var viewer = await BearerAsync(DemoIdentities.Viewer);

        (await GetAsync(CredereScopes.ApplicationsDecide, banker)).Should().Be(HttpStatusCode.OK);
        (await GetAsync(CredereScopes.LoansDisburse, banker)).Should().Be(HttpStatusCode.Forbidden);
        (await GetAsync(CredereScopes.LoansDisburse, treasury)).Should().Be(HttpStatusCode.OK);
        (await GetAsync(CredereScopes.ApplicationsAccept, treasury)).Should().Be(HttpStatusCode.Forbidden);
        (await GetAsync(CredereScopes.LoansRead, viewer)).Should().Be(HttpStatusCode.OK);
        (await GetAsync(CredereScopes.ApplicationsSubmit, viewer)).Should().Be(HttpStatusCode.Forbidden);
        (await GetAsync(CredereScopes.LoansRead, null)).Should().Be(HttpStatusCode.Unauthorized);
        Reads.Should().OnlyContain(scope => CredereScopes.All.Contains(scope));
    }

    [Fact]
    public async Task Token_ClientAskingForMoreThanTheUserMayHold_IsGrantedOnlyTheUsersScopes()
    {
        using var browser = factory.CreateBrowser();
        var client = new AuthorizationCodeClient(browser);

        var code = await client.SignInAndGetCodeAsync(
            DemoIdentities.Viewer, IssuerApiFactory.Passwords[DemoIdentities.Viewer], ["openid", CredereScopes.LoansRead, CredereScopes.LoansPayments]);
        var token = await client.ExchangeAsync(code);

        AuthorizationCodeClient.ScopesOf(token).Should().NotContain(CredereScopes.LoansPayments);
        AuthorizationCodeClient.ScopesOf(token).Should().Contain(CredereScopes.LoansRead);
    }

    [Fact]
    public async Task Token_AuthorizationCodeUsedTwice_IsRefused()
    {
        using var browser = factory.CreateBrowser();
        var client = new AuthorizationCodeClient(browser);
        var code = await client.SignInAndGetCodeAsync(
            DemoIdentities.Banker, IssuerApiFactory.Passwords[DemoIdentities.Banker], ["openid"]);

        var first = await client.ExchangeAsync(code);
        var second = await client.ExchangeAsync(code);

        first.TryGetProperty("access_token", out _).Should().BeTrue();
        second.GetProperty("error").GetString().Should().Be("invalid_grant");
    }

    [Fact]
    public async Task Token_WrongCodeVerifier_IsRefused()
    {
        using var browser = factory.CreateBrowser();
        var client = new AuthorizationCodeClient(browser);
        var code = await client.SignInAndGetCodeAsync(
            DemoIdentities.Banker, IssuerApiFactory.Passwords[DemoIdentities.Banker], ["openid"]);

        using var response = await browser.PostAsync(new Uri("/connect/token", UriKind.Relative), AuthorizationCodeClient.Form(
            new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["redirect_uri"] = IssuerApiFactory.RedirectUri,
                ["code_verifier"] = "x".PadRight(60, 'y'),
            }));

        (await AuthorizationCodeClient.ReadAsync(response)).GetProperty("error").GetString().Should().Be("invalid_grant");
    }

    [Fact]
    public async Task Token_WrongClientSecret_IsRefused()
    {
        using var browser = factory.CreateBrowser();

        using var response = await browser.PostAsync(new Uri("/connect/token", UriKind.Relative), new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["code"] = "anything",
                ["redirect_uri"] = IssuerApiFactory.RedirectUri,
                ["code_verifier"] = "x".PadRight(60, 'y'),
                ["client_id"] = IssuerApiFactory.ClientId,
                ["client_secret"] = "wrong",
            }));

        response.StatusCode.Should().BeOneOf(HttpStatusCode.BadRequest, HttpStatusCode.Unauthorized);
        (await AuthorizationCodeClient.ReadAsync(response)).GetProperty("error").GetString().Should().Be("invalid_client");
    }

    [Theory]
    [InlineData("password")]
    [InlineData("client_credentials")]
    public async Task Token_OtherGrantTypes_AreNotEnabled(string grant)
    {
        using var browser = factory.CreateBrowser();

        using var response = await browser.PostAsync(new Uri("/connect/token", UriKind.Relative), AuthorizationCodeClient.Form(
            new Dictionary<string, string>
            {
                ["grant_type"] = grant,
                ["username"] = DemoIdentities.Banker,
                ["password"] = IssuerApiFactory.Passwords[DemoIdentities.Banker],
                ["scope"] = CredereScopes.LoansRead,
            }));

        (await AuthorizationCodeClient.ReadAsync(response)).GetProperty("error").GetString().Should().Be("unsupported_grant_type");
    }

    [Fact]
    public async Task Refresh_RotatesTheRefreshTokenAndKeepsTheScopes()
    {
        using var browser = factory.CreateBrowser();
        var client = new AuthorizationCodeClient(browser);
        var code = await client.SignInAndGetCodeAsync(
            DemoIdentities.Treasury, IssuerApiFactory.Passwords[DemoIdentities.Treasury], AuthorizationCodeClient.RequestAll);
        var first = await client.ExchangeAsync(code);

        var refreshed = await client.RefreshAsync(first.GetProperty("refresh_token").GetString()!);

        refreshed.GetProperty("refresh_token").GetString().Should().NotBe(first.GetProperty("refresh_token").GetString());
        refreshed.GetProperty("access_token").GetString().Should().NotBe(first.GetProperty("access_token").GetString());
        AuthorizationCodeClient.ScopesOf(refreshed).Where(scope => scope.StartsWith("credere.", StringComparison.Ordinal))
            .Should().BeEquivalentTo(DemoIdentities.ScopesOf(DemoIdentities.Treasury));
    }

    [Fact]
    public async Task Issuer_StartedTwice_DoesNotDuplicateTheClient()
    {
        // The seeder runs on every start and must update the one client in place.
        using var again = new IssuerApiFactory();
        await again.InitializeAsync();
        try
        {
            using var browser = again.CreateBrowser();
            using var response = await browser.GetAsync(new Uri("/.well-known/openid-configuration", UriKind.Relative));
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            _ = factory.CreateBrowser();
        }
        finally
        {
            await ((IAsyncLifetime)again).DisposeAsync();
        }
    }

    private async Task<JsonElement> GetTokensAsync(string userName)
    {
        using var browser = factory.CreateBrowser();
        var client = new AuthorizationCodeClient(browser);
        var code = await client.SignInAndGetCodeAsync(userName, IssuerApiFactory.Passwords[userName], AuthorizationCodeClient.RequestAll);
        return await client.ExchangeAsync(code);
    }

    private async Task<string> BearerAsync(string userName) =>
        (await GetTokensAsync(userName)).GetProperty("access_token").GetString()!;

    private async Task<HttpStatusCode> GetAsync(string scope, string? token)
    {
        using var client = factory.CreateBrowser();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/test/" + scope, UriKind.Relative));
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    private static string[] Strings(JsonElement document, string name) =>
        [.. document.GetProperty(name).EnumerateArray().Select(item => item.GetString()!)];
}
