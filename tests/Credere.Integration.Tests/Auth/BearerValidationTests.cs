using System.Net;
using System.Net.Http.Headers;
using Credere.Api.Auth;
using FluentAssertions;
using Xunit;

namespace Credere.Integration.Tests.Auth;

/// <summary>
/// Bearer validation and the scope policies (ADR-0014; <c>docs/api.md</c>, Authorization). A missing, malformed,
/// expired, mis-addressed or wrongly signed token is 401. A valid token without the scope is 403.
/// </summary>
public sealed class BearerValidationTests(StaticKeyApiFactory factory) : IClassFixture<StaticKeyApiFactory>
{
    private const string Scope = CredereScopes.LoansRead;

    [Fact]
    public async Task Get_NoToken_Returns401WithABearerChallenge()
    {
        var response = await GetAsync(Scope, token: null);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.Should().Contain(header => header.Scheme == "Bearer");
    }

    [Theory]
    [InlineData("not-a-jwt")]
    [InlineData("a.b.c")]
    [InlineData("")]
    public async Task Get_MalformedToken_Returns401(string token)
    {
        var response = await GetAsync(Scope, token);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Get_ExpiredToken_Returns401()
    {
        var token = TestTokens.Create(factory.Signing, Scope, expiresIn: TimeSpan.FromMinutes(-5));

        (await GetAsync(Scope, token)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Get_TokenForAnotherAudience_Returns401()
    {
        var token = TestTokens.Create(factory.Signing, Scope, audience: "another-api");

        (await GetAsync(Scope, token)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Get_TokenFromAnotherIssuer_Returns401()
    {
        var token = TestTokens.Create(factory.Signing, Scope, issuer: "https://other.test/");

        (await GetAsync(Scope, token)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Get_TokenSignedWithAnotherKey_Returns401()
    {
        var token = TestTokens.Create(factory.OtherSigning, Scope);

        (await GetAsync(Scope, token)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Get_ValidTokenWithoutTheScope_Returns403()
    {
        var token = TestTokens.Create(factory.Signing, CredereScopes.DocumentsRead);

        (await GetAsync(CredereScopes.LoansDisburse, token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Get_ScopeOnlyAsAPrefixOfAnother_Returns403()
    {
        // credere.loans.read must not satisfy credere.loans.readonly-like names, nor the reverse.
        var token = TestTokens.Create(factory.Signing, "credere.loans.reads credere.loans");

        (await GetAsync(CredereScopes.LoansRead, token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Get_ValidTokenWithTheScope_Returns200()
    {
        var token = TestTokens.Create(factory.Signing, $"openid {Scope}");

        (await GetAsync(Scope, token)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Get_ScopeSentAsOneClaimPerScope_Returns200()
    {
        var token = TestTokens.Create(factory.Signing, new[] { "openid", Scope });

        (await GetAsync(Scope, token)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [MemberData(nameof(AllScopes))]
    public async Task Get_TokenWithOnlyThatScope_PassesItsOwnPolicyAndNoOther(string scope)
    {
        var token = TestTokens.Create(factory.Signing, scope);

        foreach (var endpoint in CredereScopes.All)
        {
            var expected = endpoint == scope ? HttpStatusCode.OK : HttpStatusCode.Forbidden;
            (await GetAsync(endpoint, token)).StatusCode.Should().Be(expected, $"{scope} against {endpoint}");
        }
    }

    [Fact]
    public async Task Get_HealthAndOpenApi_AreAnonymous()
    {
        using var client = factory.CreateClient();

        (await client.GetAsync(new Uri("/health", UriKind.Relative))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync(new Uri("/openapi/v1.json", UriKind.Relative))).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    public static TheoryData<string> AllScopes()
    {
        var data = new TheoryData<string>();
        foreach (var scope in CredereScopes.All)
        {
            data.Add(scope);
        }

        return data;
    }

    private async Task<HttpResponseMessage> GetAsync(string scope, string? token)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/test/" + scope, UriKind.Relative));
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await client.SendAsync(request);
    }
}
