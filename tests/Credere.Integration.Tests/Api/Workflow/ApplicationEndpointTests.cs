using System.Net;
using System.Text.Json;
using FluentAssertions;
using Xunit;

namespace Credere.Integration.Tests.Api.Workflow;

/// <summary>The application endpoints of docs/api.md (Applications): each route's happy path and its failure modes.</summary>
[Collection(WorkflowApiGroup.Name)]
[Trait("Requires", "Docker")]
public sealed class ApplicationEndpointTests(WorkflowApiFixture fixture)
{
    private const string Path = "/api/v1/applications";
    private readonly WorkflowClient _banker = new(fixture.Factory.CreateClient(WorkflowClient.Banker));

    [Fact]
    public async Task Submit_ValidApplication_Returns201WithALocationAndTheApplicationCanBeRead()
    {
        var response = await _banker.PostAsync(Path, Samples.Submit());

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var id = (await WorkflowClient.JsonAsync(response)).GetProperty("id").GetString()!;
        response.Headers.Location!.OriginalString.Should().Be($"{Path}/{id}");
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        response.Headers.CacheControl.Private.Should().BeTrue();

        var read = await WorkflowClient.JsonAsync(await _banker.GetAsync($"{Path}/{id}"));
        read.GetProperty("state").GetString().Should().Be("Submitted");
        read.GetProperty("product").GetString().Should().Be(WorkflowApiFactory.Product);
        read.GetProperty("requestedTerms").GetProperty("principal").ToString()
            .Should().Be("""{"amount":"10000.00","currency":"EUR"}""");
        read.GetProperty("requestedTerms").GetProperty("termMonths").GetInt32().Should().Be(24);
        read.GetProperty("applicant").GetProperty("dateOfBirth").GetString().Should().Be("1985-06-15");
        read.GetProperty("decidedTerms").ValueKind.Should().Be(JsonValueKind.Null);
        read.GetProperty("lastOutcome").ValueKind.Should().Be(JsonValueKind.Null);
        read.GetProperty("submittedAt").GetString().Should().EndWith("Z");
    }

    [Fact]
    public async Task Submit_SameIdempotencyKeyTwice_ReturnsTheSameApplication()
    {
        var key = Guid.NewGuid();
        var body = Samples.Submit();

        var first = await WorkflowClient.JsonAsync(await _banker.PostAsync(Path, body, key));
        var second = await _banker.PostAsync(Path, body, key);

        second.StatusCode.Should().Be(HttpStatusCode.Created);
        (await WorkflowClient.JsonAsync(second)).GetProperty("id").GetString()
            .Should().Be(first.GetProperty("id").GetString());
    }

    [Fact]
    public async Task Submit_WithoutAnIdempotencyKey_Returns400BadRequest()
    {
        var response = await _banker.PostRawAsync(Path, System.Text.Json.JsonSerializer.Serialize(Samples.Submit()), key: null);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "bad-request");
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("""{"applicant":{},"product":"TERM-FIXED","requestedTerms":{}}""")]
    public async Task Submit_MalformedBody_Returns400BadRequest(string json)
    {
        var response = await _banker.PostRawAsync(Path, json, Guid.NewGuid());

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "bad-request");
    }

    [Fact]
    public async Task Submit_UnknownField_Returns400BadRequest()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(Samples.Submit()).Replace("\"product\"", "\"unexpected\":1,\"product\"", StringComparison.Ordinal);

        var response = await _banker.PostRawAsync(Path, json, Guid.NewGuid());

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "bad-request");
    }

    [Fact]
    public async Task Submit_MoneyAsAJsonNumber_Returns400BadRequest()
    {
        var json = """
            {"applicant":{"applicantId":"3f2b1c0e-8a4d-4a43-9f61-2d8b3c6a7e10","fullName":"Test Applicant","dateOfBirth":"1985-06-15","countryCode":"DE","monthlyIncome":{"amount":4200,"currency":"EUR"},"monthlyDebtPayments":{"amount":"600.00","currency":"EUR"}},"product":"TERM-FIXED","requestedTerms":{"principal":{"amount":"10000.00","currency":"EUR"},"termMonths":24}}
            """;

        var response = await _banker.PostRawAsync(Path, json, Guid.NewGuid());

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "bad-request");
    }

    [Fact]
    public async Task Submit_InvalidFields_Returns400WithEveryFieldProblemKeyedByTheRequestField()
    {
        var body = new
        {
            applicant = new
            {
                applicantId = "not-a-guid",
                fullName = "Test Applicant",
                dateOfBirth = "15/06/1985",
                countryCode = "DE",
                monthlyIncome = Samples.Money("4200.001"),
                monthlyDebtPayments = Samples.Money("600.00", "eur"),
            },
            product = "lower-case",
            requestedTerms = new { principal = Samples.Money("ten"), termMonths = 0 },
        };

        var response = await _banker.PostAsync(Path, body);

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation");
        var errors = problem.GetProperty("errors");
        foreach (var field in new[]
        {
            "applicant.applicantId", "applicant.dateOfBirth", "applicant.monthlyIncome.amount",
            "applicant.monthlyDebtPayments.currency", "product", "requestedTerms.principal.amount", "requestedTerms.termMonths",
        })
        {
            errors.TryGetProperty(field, out _).Should().BeTrue($"{field} should be reported");
        }
    }

    [Fact]
    public async Task Get_UnknownApplication_Returns404()
    {
        var response = await _banker.GetAsync($"{Path}/{Guid.NewGuid()}");

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "not-found");
    }

    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task Get_RouteIdThatIsNotAGuid_Returns404NotBadRequest(string id)
    {
        var response = await _banker.GetAsync($"{Path}/{id}");

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "not-found");
    }

    [Fact]
    public async Task Decide_Approve_Returns200WithTheDecidedTermsAndVersion()
    {
        var id = await SubmitAsync();

        var response = await _banker.PostAsync($"{Path}/{id}/decision", Samples.Approve());

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var decision = await WorkflowClient.JsonAsync(response);
        decision.GetProperty("id").GetString().Should().Be(id);
        decision.GetProperty("outcome").GetString().Should().Be("Approve");
        decision.GetProperty("state").GetString().Should().Be("Approved");
        decision.GetProperty("termsVersion").GetInt32().Should().Be(1);
        decision.GetProperty("finalTerms").ToString()
            .Should().Be("""{"principal":{"amount":"10000.00","currency":"EUR"},"nominalRatePercent":"5","termMonths":24}""");

        var read = await WorkflowClient.JsonAsync(await _banker.GetAsync($"{Path}/{id}"));
        read.GetProperty("lastOutcome").GetString().Should().Be("Approve");
        read.GetProperty("lastRationale").GetString().Should().Be("Meets the underwriting rules.");
    }

    [Fact]
    public async Task Decide_Decline_Returns200WithoutTerms()
    {
        var id = await SubmitAsync();

        var response = await _banker.PostAsync($"{Path}/{id}/decision", new { outcome = "Decline", rationale = "Income too low." });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var decision = await WorkflowClient.JsonAsync(response);
        decision.GetProperty("state").GetString().Should().Be("Declined");
        decision.GetProperty("finalTerms").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Decide_AfterTheApplicationIsDeclined_Returns422InvalidStateTransition()
    {
        var id = await SubmitAsync();
        (await _banker.PostAsync($"{Path}/{id}/decision", new { outcome = "Decline", rationale = "Income too low." }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var response = await _banker.PostAsync($"{Path}/{id}/decision", Samples.Approve());

        var problem = await AssertProblemAsync(response, HttpStatusCode.UnprocessableEntity, "invalid-state-transition");
        problem.TryGetProperty("errors", out _).Should().BeFalse("a business failure carries no errors member");
    }

    [Fact]
    public async Task Decide_UnknownOutcome_Returns400KeyedByOutcome()
    {
        var id = await SubmitAsync();

        var response = await _banker.PostAsync($"{Path}/{id}/decision", new { outcome = "approve", rationale = "x" });

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation");
        problem.GetProperty("errors").TryGetProperty("outcome", out _).Should().BeTrue();
    }

    [Fact]
    public async Task Decide_ApprovalWithoutTerms_Returns400()
    {
        var id = await SubmitAsync();

        var response = await _banker.PostAsync($"{Path}/{id}/decision", new { outcome = "Approve", rationale = "Fine." });

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation");
    }

    [Fact]
    public async Task Decide_UnknownApplication_Returns404()
    {
        var response = await _banker.PostAsync($"{Path}/{Guid.NewGuid()}/decision", Samples.Approve());

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "not-found");
    }

    [Fact]
    public async Task List_FiltersByStateAndPagesWithALookahead()
    {
        var product = "PAGE-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var ids = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            ids.Add(await SubmitAsync(product));
        }

        (await _banker.PostAsync($"{Path}/{ids[0]}/decision", new { outcome = "Decline", rationale = "No." }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var first = await WorkflowClient.JsonAsync(await _banker.GetAsync($"{Path}?product={product}&limit=2"));
        first.GetProperty("items").GetArrayLength().Should().Be(2);
        first.GetProperty("nextOffset").GetInt32().Should().Be(2);

        var last = await WorkflowClient.JsonAsync(await _banker.GetAsync($"{Path}?product={product}&limit=2&offset=2"));
        last.GetProperty("items").GetArrayLength().Should().Be(1);
        last.GetProperty("nextOffset").ValueKind.Should().Be(JsonValueKind.Null);

        var exact = await WorkflowClient.JsonAsync(await _banker.GetAsync($"{Path}?product={product}&limit=3"));
        exact.GetProperty("items").GetArrayLength().Should().Be(3);
        exact.GetProperty("nextOffset").ValueKind.Should().Be(JsonValueKind.Null, "a full page with no further row has no next page");

        var declined = await WorkflowClient.JsonAsync(await _banker.GetAsync($"{Path}?product={product}&state=Declined"));
        var only = declined.GetProperty("items").EnumerateArray().Should().ContainSingle().Subject;
        only.GetProperty("id").GetString().Should().Be(ids[0]);
        only.GetProperty("applicantName").GetString().Should().Be("Test Applicant");
        only.TryGetProperty("applicant", out _).Should().BeFalse("a list row carries no date of birth, income or debt");
        only.GetProperty("lastOutcome").GetString().Should().Be("Decline");
    }

    [Fact]
    public async Task List_AtTheMaximumLimit_Returns200()
    {
        var response = await _banker.GetAsync($"{Path}?limit=100");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("limit=0")]
    [InlineData("limit=101")]
    [InlineData("limit=abc")]
    [InlineData("offset=-1")]
    [InlineData("state=Bogus")]
    [InlineData("submittedAfter=yesterday")]
    [InlineData("product=lower")]
    public async Task List_InvalidQuery_Returns400BadRequest(string query)
    {
        var response = await _banker.GetAsync($"{Path}?{query}");

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "bad-request");
    }

    [Fact]
    public async Task EveryResponse_EchoesTheCorrelationIdTheCallerSent()
    {
        var correlation = Guid.NewGuid();

        var response = await _banker.GetAsync($"{Path}/{Guid.NewGuid()}", correlation);

        response.Headers.GetValues("X-Correlation-Id").Should().ContainSingle().Which.Should().Be(correlation.ToString("D"));
        (await WorkflowClient.JsonAsync(response)).GetProperty("correlationId").GetString().Should().Be(correlation.ToString("D"));
    }

    private async Task<string> SubmitAsync(string product = WorkflowApiFactory.Product)
    {
        var response = await _banker.PostAsync(Path, Samples.Submit(product: product));
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await WorkflowClient.JsonAsync(response)).GetProperty("id").GetString()!;
    }

    internal static async Task<JsonElement> AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.Should().Be(status);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        var problem = await WorkflowClient.JsonAsync(response);
        problem.GetProperty("code").GetString().Should().Be(code);
        problem.GetProperty("type").GetString().Should().Be("urn:credere:error:" + code);
        problem.GetProperty("status").GetInt32().Should().Be((int)status);
        Guid.TryParse(problem.GetProperty("correlationId").GetString(), out _).Should().BeTrue();
        return problem;
    }
}
