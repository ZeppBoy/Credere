using System.Net;
using System.Text.Json;
using Credere.Modules.Servicing.Application.Queries.QuotePayoff;
using Credere.Modules.Servicing.Contracts;
using FluentAssertions;
using Xunit;
using static Credere.Integration.Tests.Api.Workflow.ApplicationEndpointTests;

namespace Credere.Integration.Tests.Api.Workflow;

/// <summary>The disbursement-intent and loan endpoints of docs/api.md: each route's happy path and its failure modes.</summary>
[Collection(WorkflowApiGroup.Name)]
[Trait("Requires", "Docker")]
public sealed class LoanEndpointTests
{
    private readonly WorkflowClient _banker;
    private readonly Seeding _seed;

    public LoanEndpointTests(WorkflowApiFixture fixture)
    {
        _banker = new WorkflowClient(fixture.Factory.CreateClient(WorkflowClient.Banker));
        _seed = new Seeding(fixture.Factory, _banker);
    }

    [Fact]
    public async Task Intent_Pending_IsReadableByIdAndFoundBySourceReference()
    {
        var (applicationId, intentId) = await _seed.PendingIntentAsync();

        var intent = await WorkflowClient.JsonAsync(await _banker.GetAsync($"/api/v1/disbursement-intents/{intentId}"));
        intent.GetProperty("state").GetString().Should().Be("Pending");
        intent.GetProperty("sourceReference").GetString().Should().Be(applicationId);
        intent.GetProperty("product").GetString().Should().Be(WorkflowApiFactory.Product);
        intent.GetProperty("acceptedTermsVersion").GetInt32().Should().Be(1);
        intent.GetProperty("loanId").ValueKind.Should().Be(JsonValueKind.Null);
        intent.GetProperty("terms").ToString()
            .Should().Be("""{"principal":{"amount":"10000.00","currency":"EUR"},"nominalRatePercent":"5","termMonths":24}""");

        var found = await WorkflowClient.JsonAsync(
            await _banker.GetAsync($"/api/v1/disbursement-intents?sourceReference={applicationId}&state=Pending"));
        found.GetProperty("items").EnumerateArray().Should().ContainSingle()
            .Which.GetProperty("id").GetString().Should().Be(intentId);
        found.GetProperty("nextOffset").ValueKind.Should().Be(JsonValueKind.Null);

        var disbursed = await WorkflowClient.JsonAsync(
            await _banker.GetAsync($"/api/v1/disbursement-intents?sourceReference={applicationId}&state=Disbursed"));
        disbursed.GetProperty("items").GetArrayLength().Should().Be(0);
    }

    [Theory]
    [InlineData("state=Bogus")]
    [InlineData("sourceReference=nope")]
    [InlineData("limit=101")]
    public async Task Intent_InvalidQuery_Returns400(string query)
    {
        var response = await _banker.GetAsync($"/api/v1/disbursement-intents?{query}");

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "bad-request");
    }

    [Fact]
    public async Task Intent_Unknown_Returns404()
    {
        var response = await _banker.GetAsync($"/api/v1/disbursement-intents/{Guid.NewGuid()}");

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "not-found");
    }

    [Fact]
    public async Task Disburse_PendingIntent_Returns201AndTheIntentLinksTheLoan()
    {
        var (_, intentId) = await _seed.PendingIntentAsync();

        var response = await _banker.PostAsync(
            $"/api/v1/disbursement-intents/{intentId}/disbursement",
            new { disbursementDate = Seeding.DisbursementDate, firstPaymentDate = Seeding.FirstPaymentDate });

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var loanId = (await WorkflowClient.JsonAsync(response)).GetProperty("loanId").GetString()!;
        response.Headers.Location!.OriginalString.Should().Be($"/api/v1/loans/{loanId}");
        var intent = await WorkflowClient.JsonAsync(await _banker.GetAsync($"/api/v1/disbursement-intents/{intentId}"));
        intent.GetProperty("state").GetString().Should().Be("Disbursed");
        intent.GetProperty("loanId").GetString().Should().Be(loanId);
    }

    [Fact]
    public async Task Disburse_RetriedWithTheSameKey_ReturnsTheSameLoan()
    {
        var (_, intentId) = await _seed.PendingIntentAsync();
        var key = Guid.NewGuid();
        var body = new { disbursementDate = Seeding.DisbursementDate, firstPaymentDate = Seeding.FirstPaymentDate };

        var first = await WorkflowClient.JsonAsync(await _banker.PostAsync($"/api/v1/disbursement-intents/{intentId}/disbursement", body, key));
        var second = await _banker.PostAsync($"/api/v1/disbursement-intents/{intentId}/disbursement", body, key);

        second.StatusCode.Should().Be(HttpStatusCode.Created);
        (await WorkflowClient.JsonAsync(second)).GetProperty("loanId").GetString().Should().Be(first.GetProperty("loanId").GetString());
    }

    [Fact]
    public async Task Disburse_AlreadyDisbursedIntentWithANewKey_Returns422()
    {
        var loanId = await _seed.DisbursedLoanAsync();
        var loan = await WorkflowClient.JsonAsync(await _banker.GetAsync($"/api/v1/loans/{loanId}"));
        var intents = await WorkflowClient.JsonAsync(await _banker.GetAsync(
            $"/api/v1/disbursement-intents?sourceReference={loan.GetProperty("sourceReference").GetString()}"));
        var intentId = intents.GetProperty("items")[0].GetProperty("id").GetString();

        var response = await _banker.PostAsync(
            $"/api/v1/disbursement-intents/{intentId}/disbursement",
            new { disbursementDate = Seeding.DisbursementDate, firstPaymentDate = Seeding.FirstPaymentDate });

        await AssertProblemAsync(response, HttpStatusCode.UnprocessableEntity, "invalid-state-transition");
    }

    [Fact]
    public async Task Disburse_BadDates_Returns400KeyedByEachField()
    {
        var (_, intentId) = await _seed.PendingIntentAsync();

        var response = await _banker.PostAsync(
            $"/api/v1/disbursement-intents/{intentId}/disbursement",
            new { disbursementDate = "15-01-2026", firstPaymentDate = "2026-13-01" });

        var errors = (await AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation")).GetProperty("errors");
        errors.TryGetProperty("disbursementDate", out _).Should().BeTrue();
        errors.TryGetProperty("firstPaymentDate", out _).Should().BeTrue();
    }

    [Fact]
    public async Task Disburse_UnknownIntent_Returns404()
    {
        var response = await _banker.PostAsync(
            $"/api/v1/disbursement-intents/{Guid.NewGuid()}/disbursement",
            new { disbursementDate = Seeding.DisbursementDate, firstPaymentDate = Seeding.FirstPaymentDate });

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "not-found");
    }

    [Fact]
    public async Task Loan_Disbursed_ShowsWhatServicingHolds()
    {
        var loanId = await _seed.DisbursedLoanAsync();

        var loan = await WorkflowClient.JsonAsync(await _banker.GetAsync($"/api/v1/loans/{loanId}"));

        loan.GetProperty("id").GetString().Should().Be(loanId);
        loan.GetProperty("state").GetString().Should().Be("Disbursed");
        loan.GetProperty("principal").ToString().Should().Be("""{"amount":"10000.00","currency":"EUR"}""");
        loan.GetProperty("remainingPrincipal").GetProperty("amount").GetString().Should().Be("10000.00");
        loan.GetProperty("nominalRatePercent").GetString().Should().Be("5");
        loan.GetProperty("termMonths").GetInt32().Should().Be(24);
        loan.GetProperty("frequency").GetString().Should().Be("Monthly");
        loan.GetProperty("repayment").GetString().Should().Be("InterestOnlyBullet");
        loan.GetProperty("dayCountConvention").GetString().Should().Be("30E/360");
        loan.GetProperty("disbursementDate").GetString().Should().Be(Seeding.DisbursementDate);
        loan.GetProperty("firstPaymentDate").GetString().Should().Be(Seeding.FirstPaymentDate);
        loan.GetProperty("daysPastDue").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Loan_Unknown_Returns404ForTheLoanItsScheduleAndItsTimeline()
    {
        var id = Guid.NewGuid();
        foreach (var path in new[] { "", "/schedule", "/timeline", "/payoff-quote?payoffDate=2026-03-01" })
        {
            var response = await _banker.GetAsync($"/api/v1/loans/{id}{path}");

            await AssertProblemAsync(response, HttpStatusCode.NotFound, "not-found");
        }
    }

    [Fact]
    public async Task Loans_List_FiltersAndPages()
    {
        var first = await _seed.DisbursedLoanAsync();
        await _seed.DisbursedLoanAsync();
        var filter = $"state=Disbursed&product={WorkflowApiFactory.Product}&disbursedFrom={Seeding.DisbursementDate}&disbursedTo={Seeding.DisbursementDate}";

        var all = await WorkflowClient.JsonAsync(await _banker.GetAsync($"/api/v1/loans?{filter}&limit=100"));
        all.GetProperty("items").EnumerateArray().Select(row => row.GetProperty("id").GetString()).Should().Contain(first);
        var row = all.GetProperty("items")[0];
        row.GetProperty("state").GetString().Should().Be("Disbursed");
        row.GetProperty("disbursementDate").GetString().Should().Be(Seeding.DisbursementDate);
        row.GetProperty("principal").GetProperty("currency").GetString().Should().Be("EUR");
        row.TryGetProperty("feesOutstanding", out _).Should().BeFalse("a list row is a summary");

        var page = await WorkflowClient.JsonAsync(await _banker.GetAsync($"/api/v1/loans?{filter}&limit=1"));
        page.GetProperty("items").GetArrayLength().Should().Be(1);
        page.GetProperty("nextOffset").GetInt32().Should().Be(1, "a second loan matches, so another page exists");

        var otherDate = await WorkflowClient.JsonAsync(await _banker.GetAsync(
            $"/api/v1/loans?disbursedFrom=2030-01-01&limit=1"));
        otherDate.GetProperty("items").GetArrayLength().Should().Be(0);
        otherDate.GetProperty("nextOffset").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Theory]
    [InlineData("state=Bogus")]
    [InlineData("disbursedFrom=yesterday")]
    [InlineData("offset=-5")]
    public async Task Loans_InvalidQuery_Returns400(string query)
    {
        var response = await _banker.GetAsync($"/api/v1/loans?{query}");

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "bad-request");
    }

    [Fact]
    public async Task Schedule_ReturnsTheOriginalDatedRows()
    {
        var loanId = await _seed.DisbursedLoanAsync();
        var servicing = _seed.Servicing;

        var wire = await WorkflowClient.JsonAsync(await _banker.GetAsync($"/api/v1/loans/{loanId}/schedule"));

        var schedule = await servicing.GetScheduleAsync(new LoanId(Guid.Parse(loanId)), CancellationToken.None);
        var rows = wire.GetProperty("rows");
        rows.GetArrayLength().Should().Be(schedule!.Rows.Count).And.Be(24);
        rows[0].GetProperty("paymentDate").GetString().Should().Be(Seeding.FirstPaymentDate);
        rows[0].GetProperty("interestDue").GetProperty("amount").GetString().Should().Be("41.67");
        rows[23].GetProperty("closingBalance").GetProperty("amount").GetString().Should().Be("0.00");
        for (var i = 0; i < schedule.Rows.Count; i++)
        {
            rows[i].GetProperty("totalPayment").GetProperty("amount").GetString()
                .Should().Be(schedule.Rows[i].TotalPayment.Amount.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    [Fact]
    public async Task Timeline_ListsTheHistoryNewestFirstWithoutPayloads()
    {
        var loanId = await _seed.ActiveLoanAsync();

        var all = await WorkflowClient.JsonAsync(await _banker.GetAsync($"/api/v1/loans/{loanId}/timeline"));
        var items = all.GetProperty("items");
        items.EnumerateArray().Select(entry => entry.GetProperty("eventType").GetString())
            .Should().Equal("LoanActivated", "LoanDisbursed");
        items[0].GetProperty("version").GetInt64().Should().BeGreaterThan(items[1].GetProperty("version").GetInt64());
        items[0].GetProperty("occurredAt").GetString().Should().Be(Seeding.ActivationDate);
        items[0].GetProperty("recordedAt").GetString().Should().EndWith("Z");
        items[0].EnumerateObject().Select(property => property.Name)
            .Should().BeEquivalentTo("version", "eventType", "occurredAt", "recordedAt");

        var first = await WorkflowClient.JsonAsync(await _banker.GetAsync($"/api/v1/loans/{loanId}/timeline?limit=1"));
        first.GetProperty("items").GetArrayLength().Should().Be(1);
        first.GetProperty("nextOffset").GetInt32().Should().Be(1);
        var second = await WorkflowClient.JsonAsync(await _banker.GetAsync($"/api/v1/loans/{loanId}/timeline?limit=1&offset=1"));
        second.GetProperty("items")[0].GetProperty("eventType").GetString().Should().Be("LoanDisbursed");
        second.GetProperty("nextOffset").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Timeline_AtTheMaximumLimit_Returns200AndOverTheMaximumReturns400()
    {
        var loanId = await _seed.DisbursedLoanAsync();

        (await _banker.GetAsync($"/api/v1/loans/{loanId}/timeline?limit=100")).StatusCode.Should().Be(HttpStatusCode.OK);
        await AssertProblemAsync(
            await _banker.GetAsync($"/api/v1/loans/{loanId}/timeline?limit=101"), HttpStatusCode.BadRequest, "bad-request");
    }

    [Fact]
    public async Task Activate_DisbursedLoan_Returns204AndTheLoanIsActive()
    {
        var loanId = await _seed.DisbursedLoanAsync();

        var response = await _banker.PostAsync($"/api/v1/loans/{loanId}/activation", new { effectiveDate = Seeding.ActivationDate });

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await WorkflowClient.JsonAsync(await _banker.GetAsync($"/api/v1/loans/{loanId}")))
            .GetProperty("state").GetString().Should().Be("Active");
    }

    [Fact]
    public async Task Activate_AnActiveLoanWithANewKey_Returns422InvalidStateTransition()
    {
        var loanId = await _seed.ActiveLoanAsync();

        var response = await _banker.PostAsync($"/api/v1/loans/{loanId}/activation", new { effectiveDate = Seeding.ActivationDate });

        await AssertProblemAsync(response, HttpStatusCode.UnprocessableEntity, "invalid-state-transition");
    }

    [Fact]
    public async Task Activate_RetriedWithTheSameKey_ReturnsTheOriginalSuccess()
    {
        var loanId = await _seed.DisbursedLoanAsync();
        var key = Guid.NewGuid();
        var body = new { effectiveDate = Seeding.ActivationDate };

        (await _banker.PostAsync($"/api/v1/loans/{loanId}/activation", body, key)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await _banker.PostAsync($"/api/v1/loans/{loanId}/activation", body, key)).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Theory]
    [InlineData("2026/01/16")]
    [InlineData("")]
    public async Task Activate_BadDate_Returns400(string date)
    {
        var loanId = await _seed.DisbursedLoanAsync();

        var response = await _banker.PostAsync($"/api/v1/loans/{loanId}/activation", new { effectiveDate = date });

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation");
        problem.GetProperty("errors").TryGetProperty("effectiveDate", out _).Should().BeTrue();
    }

    [Fact]
    public async Task Activate_UnknownLoan_Returns404()
    {
        var response = await _banker.PostAsync($"/api/v1/loans/{Guid.NewGuid()}/activation", new { effectiveDate = Seeding.ActivationDate });

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "not-found");
    }

    [Fact]
    public async Task Payment_OnAnActiveLoan_ReturnsTheAllocationServicingComputed()
    {
        var loanId = await _seed.ActiveLoanAsync();

        var response = await _banker.PostAsync(
            $"/api/v1/loans/{loanId}/payments", new { amount = Samples.Money("1000.00"), effectiveDate = "2026-02-16" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var payment = await WorkflowClient.JsonAsync(response);
        Guid.TryParse(payment.GetProperty("paymentId").GetString(), out _).Should().BeTrue();
        var allocation = payment.GetProperty("allocation");
        var loan = await _seed.Servicing.GetAsync(new LoanId(Guid.Parse(loanId)), CancellationToken.None);
        payment.GetProperty("state").GetString().Should().Be(loan!.State.ToString());
        allocation.GetProperty("newRemainingPrincipal").GetProperty("amount").GetString()
            .Should().Be(loan.RemainingPrincipal.Amount.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
        allocation.GetProperty("newFeesOutstanding").GetProperty("amount").GetString()
            .Should().Be(loan.FeesOutstanding.Amount.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
        allocation.GetProperty("excess").GetProperty("currency").GetString().Should().Be("EUR");
    }

    [Fact]
    public async Task Payment_RetriedWithTheSameKey_IsAppliedOnce()
    {
        var loanId = await _seed.ActiveLoanAsync();
        var key = Guid.NewGuid();
        var body = new { amount = Samples.Money("1000.00"), effectiveDate = "2026-02-16" };

        var first = await WorkflowClient.JsonAsync(await _banker.PostAsync($"/api/v1/loans/{loanId}/payments", body, key));
        var afterFirst = await WorkflowClient.JsonAsync(await _banker.GetAsync($"/api/v1/loans/{loanId}"));
        var second = await _banker.PostAsync($"/api/v1/loans/{loanId}/payments", body, key);

        second.StatusCode.Should().Be(HttpStatusCode.OK);
        (await WorkflowClient.JsonAsync(second)).GetProperty("paymentId").GetString()
            .Should().Be(first.GetProperty("paymentId").GetString());
        (await WorkflowClient.JsonAsync(await _banker.GetAsync($"/api/v1/loans/{loanId}"))).ToString()
            .Should().Be(afterFirst.ToString());
    }

    [Theory]
    [InlineData("0.00", "EUR")]
    [InlineData("-5.00", "EUR")]
    [InlineData("10.001", "EUR")]
    [InlineData("10.25000000000000000000000000001", "EUR")] // past decimal's 28 digits: parsing alone would round it to 10.25
    [InlineData("abc", "EUR")]
    [InlineData("10.00", "eur")]
    public async Task Payment_InvalidAmount_Returns400(string amount, string currency)
    {
        var loanId = await _seed.ActiveLoanAsync();

        var response = await _banker.PostAsync(
            $"/api/v1/loans/{loanId}/payments", new { amount = Samples.Money(amount, currency), effectiveDate = "2026-02-16" });

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation");
    }

    [Fact]
    public async Task Payment_OnALoanThatIsNotActive_Returns422()
    {
        var loanId = await _seed.DisbursedLoanAsync();

        var response = await _banker.PostAsync(
            $"/api/v1/loans/{loanId}/payments", new { amount = Samples.Money("100.00"), effectiveDate = "2026-02-16" });

        await AssertProblemAsync(response, HttpStatusCode.UnprocessableEntity, "invalid-state-transition");
    }

    [Fact]
    public async Task Payment_UnknownLoan_Returns404()
    {
        var response = await _banker.PostAsync(
            $"/api/v1/loans/{Guid.NewGuid()}/payments", new { amount = Samples.Money("100.00"), effectiveDate = "2026-02-16" });

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "not-found");
    }

    [Fact]
    public async Task Payoff_QuoteThenExecute_PaysTheLoanOffAtTheQuotedTotal()
    {
        var loanId = await _seed.ActiveLoanAsync();

        var quoteResponse = await _banker.GetAsync($"/api/v1/loans/{loanId}/payoff-quote?payoffDate=2026-02-16");

        quoteResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var quote = await WorkflowClient.JsonAsync(quoteResponse);
        var servicingQuote = (await _seed.Servicing.QuotePayoffAsync(
            new QuotePayoff(new LoanId(Guid.Parse(loanId)), new NodaTime.LocalDate(2026, 2, 16)), CancellationToken.None)).Value;
        quote.GetProperty("total").GetProperty("amount").GetString()
            .Should().Be(servicingQuote.Total.Amount.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
        quote.GetProperty("principal").GetProperty("amount").GetString().Should().Be("10000.00");
        quote.GetProperty("payoffDate").GetString().Should().Be("2026-02-16");

        var executed = await _banker.PostAsync(
            $"/api/v1/loans/{loanId}/payoff",
            new { payoffDate = "2026-02-16", quotedTotal = JsonSerializer.Deserialize<JsonElement>(quote.GetProperty("total").GetRawText()) });

        executed.StatusCode.Should().Be(HttpStatusCode.OK);
        (await WorkflowClient.JsonAsync(executed)).GetProperty("allocation").GetProperty("newRemainingPrincipal")
            .GetProperty("amount").GetString().Should().Be("0.00");
        (await WorkflowClient.JsonAsync(await _banker.GetAsync($"/api/v1/loans/{loanId}")))
            .GetProperty("state").GetString().Should().Be("PaidOff");
    }

    [Fact]
    public async Task Payoff_WithAStaleQuote_Returns422WithBothTotals()
    {
        var loanId = await _seed.ActiveLoanAsync();

        var response = await _banker.PostAsync(
            $"/api/v1/loans/{loanId}/payoff", new { payoffDate = "2026-02-16", quotedTotal = Samples.Money("1.00") });

        var problem = await AssertProblemAsync(response, HttpStatusCode.UnprocessableEntity, "payoff-quote-stale");
        problem.GetProperty("quotedTotal").ToString().Should().Be("""{"amount":"1.00","currency":"EUR"}""");
        problem.GetProperty("currentTotal").GetProperty("currency").GetString().Should().Be("EUR");
        problem.GetProperty("currentTotal").GetProperty("amount").GetString().Should().NotBe("1.00");
        (await WorkflowClient.JsonAsync(await _banker.GetAsync($"/api/v1/loans/{loanId}")))
            .GetProperty("state").GetString().Should().Be("Active", "a stale quote changes nothing");
    }

    [Theory]
    [InlineData("")]
    [InlineData("?payoffDate=")]
    [InlineData("?payoffDate=tomorrow")]
    public async Task PayoffQuote_MissingOrBadDate_Returns400KeyedByPayoffDate(string query)
    {
        var loanId = await _seed.ActiveLoanAsync();

        var response = await _banker.GetAsync($"/api/v1/loans/{loanId}/payoff-quote{query}");

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation");
        problem.GetProperty("errors").TryGetProperty("payoffDate", out _).Should().BeTrue();
    }

    [Fact]
    public async Task Payoff_BadBody_Returns400()
    {
        var loanId = await _seed.ActiveLoanAsync();

        var response = await _banker.PostAsync(
            $"/api/v1/loans/{loanId}/payoff", new { payoffDate = "soon", quotedTotal = Samples.Money("x") });

        var errors = (await AssertProblemAsync(response, HttpStatusCode.BadRequest, "validation")).GetProperty("errors");
        errors.TryGetProperty("payoffDate", out _).Should().BeTrue();
        errors.TryGetProperty("quotedTotal.amount", out _).Should().BeTrue();
    }

    [Fact]
    public async Task Post_WithoutAnIdempotencyKeyOrWithABadOne_Returns400()
    {
        var loanId = await _seed.DisbursedLoanAsync();
        var body = "{\"effectiveDate\":\"2026-01-16\"}";
        var path = $"/api/v1/loans/{loanId}/activation";

        await AssertProblemAsync(await _banker.PostRawAsync(path, body, key: null), HttpStatusCode.BadRequest, "bad-request");
        await AssertProblemAsync(await _banker.PostRawAsync(path, body, key: Guid.Empty), HttpStatusCode.BadRequest, "bad-request");
    }

    [Fact]
    public async Task Request_WithoutACorrelationId_GetsOneInTheResponse()
    {
        var response = await _banker.GetAsync("/api/v1/loans?limit=1");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        Guid.TryParse(response.Headers.GetValues("X-Correlation-Id").Single(), out var generated).Should().BeTrue();
        generated.Should().NotBe(Guid.Empty);
    }

    [Fact]
    public async Task Request_WithAMalformedCorrelationId_Returns400WithAGeneratedOne()
    {
        var response = await _banker.GetRawHeaderAsync("/api/v1/loans?limit=1", "X-Correlation-Id", "not-a-guid");

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest, "bad-request");
        problem.GetProperty("correlationId").GetString().Should().Be(response.Headers.GetValues("X-Correlation-Id").Single());
    }
}
