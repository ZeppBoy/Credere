using System.Net;
using Credere.Api.Auth;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Credere.Integration.Tests.Api.Workflow;

/// <summary>
/// Every workflow route requires the scope that docs/api.md (Authorization and Endpoints) names for it. The table below
/// is that document's, so a route added without a policy, or with the wrong one, fails here.
/// </summary>
[Collection(WorkflowApiGroup.Name)]
[Trait("Requires", "Docker")]
public sealed class AuthorizationTests(WorkflowApiFixture fixture)
{
    private static readonly Guid Id = Guid.NewGuid();

    public static TheoryData<string, string, string, string> Routes => new()
    {
        { "GET", "/api/v1/applications", CredereScopes.ApplicationsRead, "/api/v1/applications" },
        { "GET", "/api/v1/applications/{id}", CredereScopes.ApplicationsRead, $"/api/v1/applications/{Id}" },
        { "POST", "/api/v1/applications", CredereScopes.ApplicationsSubmit, "/api/v1/applications" },
        { "POST", "/api/v1/applications/{id}/decision", CredereScopes.ApplicationsDecide, $"/api/v1/applications/{Id}/decision" },
        { "GET", "/api/v1/disbursement-intents", CredereScopes.LoansRead, "/api/v1/disbursement-intents" },
        { "GET", "/api/v1/disbursement-intents/{id}", CredereScopes.LoansRead, $"/api/v1/disbursement-intents/{Id}" },
        { "POST", "/api/v1/disbursement-intents/{id}/disbursement", CredereScopes.LoansDisburse, $"/api/v1/disbursement-intents/{Id}/disbursement" },
        { "GET", "/api/v1/loans", CredereScopes.LoansRead, "/api/v1/loans" },
        { "GET", "/api/v1/loans/{id}", CredereScopes.LoansRead, $"/api/v1/loans/{Id}" },
        { "GET", "/api/v1/loans/{id}/schedule", CredereScopes.LoansRead, $"/api/v1/loans/{Id}/schedule" },
        { "GET", "/api/v1/loans/{id}/timeline", CredereScopes.LoansRead, $"/api/v1/loans/{Id}/timeline" },
        { "POST", "/api/v1/loans/{id}/activation", CredereScopes.LoansActivate, $"/api/v1/loans/{Id}/activation" },
        { "POST", "/api/v1/loans/{id}/payments", CredereScopes.LoansPayments, $"/api/v1/loans/{Id}/payments" },
        { "GET", "/api/v1/loans/{id}/payoff-quote", CredereScopes.LoansRead, $"/api/v1/loans/{Id}/payoff-quote" },
        { "POST", "/api/v1/loans/{id}/payoff", CredereScopes.LoansPayoff, $"/api/v1/loans/{Id}/payoff" },
    };

    [Theory]
    [MemberData(nameof(Routes))]
    public void Route_RequiresAuthenticationAndItsScopePolicy(string method, string pattern, string scope, string path)
    {
        _ = path;
        var endpoint = fixture.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Single(candidate => candidate.RoutePattern.RawText == pattern
                && candidate.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Contains(method));

        var policies = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(data => data.Policy).ToArray();

        policies.Should().Contain(scope);
        endpoint.Metadata.GetMetadata<IAllowAnonymous>().Should().BeNull();
    }

    [Fact]
    public void EveryApiRoute_IsInTheTable()
    {
        var routes = fixture.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText!.StartsWith("/api/v1", StringComparison.Ordinal))
            .Select(endpoint => $"{endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Single()} {endpoint.RoutePattern.RawText}");

        var documented = Routes.Select(row => $"{(string)row[0]} {(string)row[1]}");

        routes.Should().BeEquivalentTo(documented);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Request_WithoutAToken_Returns401(string method, string pattern, string scope, string path)
    {
        _ = (pattern, scope);
        using var client = fixture.Factory.CreateClient(scopes: null);

        var response = await SendAsync(client, method, path);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.Should().Contain(header => header.Scheme == "Bearer");
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Request_WithEveryScopeExceptTheRoutes_Returns403(string method, string pattern, string scope, string path)
    {
        _ = pattern;
        using var client = fixture.Factory.CreateClient(CredereScopes.All.Where(candidate => candidate != scope));

        var response = await SendAsync(client, method, path);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Request_WithOnlyTheRoutesScope_IsNotTurnedAway(string method, string pattern, string scope, string path)
    {
        _ = pattern;
        using var client = fixture.Factory.CreateClient([scope]);

        var response = await SendAsync(client, method, path);

        response.StatusCode.Should().NotBe(HttpStatusCode.Unauthorized).And.NotBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Viewer_CanReadButNotChangeAnything()
    {
        var viewer = new WorkflowClient(fixture.Factory.CreateClient(WorkflowClient.Viewer));

        (await viewer.GetAsync("/api/v1/applications")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await viewer.GetAsync("/api/v1/loans")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await viewer.PostAsync("/api/v1/applications", Samples.Submit())).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await viewer.PostAsync($"/api/v1/loans/{Id}/payments", new { })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string method, string path)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method == "POST")
        {
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("D"));
            request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
        }

        return await client.SendAsync(request).ConfigureAwait(false);
    }
}
