using Credere.Api.Auth;
using Credere.Api.Transport;
using Credere.Modules.Origination;
using Credere.Modules.Origination.Application.Commands.DecideApplication;
using Credere.Modules.Origination.Application.Commands.SubmitApplication;
using Credere.Modules.Origination.Application.Queries.ListApplications;
using Credere.Modules.Origination.Contracts;
using Microsoft.AspNetCore.Http.HttpResults;
using Wire = Credere.Api.Transport.Wire;

namespace Credere.Api.Endpoints.Workflow;

/// <summary>The application endpoints of docs/api.md (Applications). Acceptance is added with M3-F2 (#143).</summary>
internal static class ApplicationEndpoints
{
    internal static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/applications", ListAsync)
            .WithName("ListApplications")
            .DescribePaging()
            .DescribeQuery("state", "Filter by application state. Repeat the parameter to match several.", repeatable: true)
            .DescribeQuery("product", "Filter by product code.")
            .DescribeQuery("submittedAfter", "Only applications submitted after this ISO 8601 UTC instant.")
            .DescribeQuery("submittedBefore", "Only applications submitted before this ISO 8601 UTC instant.")
            .RequireAuthorization(CredereScopes.ApplicationsRead);
        api.MapGet("/applications/{id}", GetAsync)
            .WithName("GetApplication")
            .DescribeNotFound()
            .RequireAuthorization(CredereScopes.ApplicationsRead);
        api.MapPost("/applications", SubmitAsync)
            .WithName("SubmitApplication")
            .DescribeCommand<Wire.SubmitApplicationRequest>()
            .RequireAuthorization(CredereScopes.ApplicationsSubmit);
        api.MapPost("/applications/{id}/decision", DecideAsync)
            .WithName("DecideApplication")
            .DescribeCommand<Wire.DecideApplicationRequest>()
            .DescribeNotFound()
            .RequireAuthorization(CredereScopes.ApplicationsDecide);
    }

    private static async Task<Results<Ok<Wire.Page<Wire.ApplicationSummary>>, ProblemHttpResult>> ListAsync(
        HttpContext http, IOriginationModule origination, CancellationToken cancellationToken)
    {
        var call = ApiCall.From(http);
        var page = PageQuery.Read(http.Request.Query);
        if (!page.IsSuccess)
        {
            return call.Problem(page.Error);
        }

        var query = new QueryReader(http.Request.Query);
        var states = query.EnumList<LoanApplicationState>("state");
        var productText = query.Text("product");
        var after = query.Instant("submittedAfter");
        var before = query.Instant("submittedBefore");
        if (query.Error is not null)
        {
            return call.Problem(query.Error);
        }

        ProductCode? product = null;
        if (productText is not null)
        {
            var created = ProductCode.Create(productText);
            if (!created.IsSuccess)
            {
                return call.Problem(new BadRequestError("product must be 1 to 32 characters of A-Z, 0-9, '-' and '_'."));
            }

            product = created.Value;
        }

        var filters = new ApplicationListFilters(states, product, after, before, page.Value.FacadeLimit, page.Value.Offset);
        var result = await origination.ListAsync(filters, cancellationToken).ConfigureAwait(false);
        return result.IsSuccess
            ? TypedResults.Ok(page.Value.ToPage(result.Value, WireMap.Summary))
            : call.Problem(result.Error);
    }

    private static async Task<Results<Ok<Wire.Application>, ProblemHttpResult>> GetAsync(
        string id, HttpContext http, IOriginationModule origination, CancellationToken cancellationToken)
    {
        var call = ApiCall.From(http);
        if (!ApiCall.TryRouteId(id, out var guid))
        {
            return call.NotFound();
        }

        var view = await origination.GetAsync(new LoanApplicationId(guid), cancellationToken).ConfigureAwait(false);
        return view is null ? call.NotFound() : TypedResults.Ok(WireMap.Application(view));
    }

    private static async Task<Results<Created<Wire.ApplicationCreated>, ProblemHttpResult>> SubmitAsync(
        HttpContext http, IOriginationModule origination, CancellationToken cancellationToken)
    {
        var call = ApiCall.From(http);
        var key = call.IdempotencyKey();
        if (!key.IsSuccess)
        {
            return call.Problem(key.Error);
        }

        var body = await call.ReadBodyAsync<Wire.SubmitApplicationRequest>(cancellationToken).ConfigureAwait(false);
        if (!body.IsSuccess)
        {
            return call.Problem(body.Error);
        }

        var errors = new FieldErrors();
        var request = body.Value;
        var applicantId = ParseGuid(request.Applicant.ApplicantId, "applicant.applicantId", errors);
        var birthDate = WireParse.Date(request.Applicant.DateOfBirth, "applicant.dateOfBirth", errors);
        var income = WireParse.Money(request.Applicant.MonthlyIncome, "applicant.monthlyIncome", errors);
        var debt = WireParse.Money(request.Applicant.MonthlyDebtPayments, "applicant.monthlyDebtPayments", errors);
        var principal = WireParse.Money(request.RequestedTerms.Principal, "requestedTerms.principal", errors);
        var term = WireParse.Term(request.RequestedTerms.TermMonths, "requestedTerms.termMonths", errors);
        var product = ProductCode.Create(request.Product);
        if (!product.IsSuccess)
        {
            errors.Add("product", product.Error);
        }

        if (errors.Any)
        {
            return call.Problem(errors.ToError());
        }

        var command = new SubmitApplication(
            key.Value,
            new ApplicantSnapshot(
                applicantId!.Value, request.Applicant.FullName, birthDate!.Value, request.Applicant.CountryCode, income!, debt!),
            product.Value,
            new RequestedTerms(principal!, term!),
            call.CorrelationId);
        var result = await origination.SubmitAsync(command, cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return call.Problem(result.Error);
        }

        var created = WireMap.Id(result.Value.Value);
        return TypedResults.Created($"/api/v1/applications/{created}", new Wire.ApplicationCreated(created));
    }

    private static async Task<Results<Ok<Wire.Decision>, ProblemHttpResult>> DecideAsync(
        string id, HttpContext http, IOriginationModule origination, CancellationToken cancellationToken)
    {
        var call = ApiCall.From(http);
        if (!ApiCall.TryRouteId(id, out var guid))
        {
            return call.NotFound();
        }

        var key = call.IdempotencyKey();
        if (!key.IsSuccess)
        {
            return call.Problem(key.Error);
        }

        var body = await call.ReadBodyAsync<Wire.DecideApplicationRequest>(cancellationToken).ConfigureAwait(false);
        if (!body.IsSuccess)
        {
            return call.Problem(body.Error);
        }

        var errors = new FieldErrors();
        var request = body.Value;
        var outcome = WireParse.EnumName<DecisionOutcome>(request.Outcome, "outcome", errors);
        var terms = ParseTerms(request.FinalTerms, "finalTerms", errors);
        if (errors.Any)
        {
            return call.Problem(errors.ToError());
        }

        var command = new DecideApplication(
            key.Value, new LoanApplicationId(guid), outcome!.Value, request.Rationale, terms, call.CorrelationId);
        var result = await origination.DecideAsync(command, cancellationToken).ConfigureAwait(false);
        return result.IsSuccess
            ? TypedResults.Ok(WireMap.Decision(result.Value))
            : call.Problem(result.Error);
    }

    private static DecidedTerms? ParseTerms(Wire.DecidedTerms? wire, string field, FieldErrors errors)
    {
        if (wire is null)
        {
            return null;
        }

        var principal = WireParse.Money(wire.Principal, field + ".principal", errors);
        var rate = WireParse.Percent(wire.NominalRatePercent, field + ".nominalRatePercent", errors);
        var term = WireParse.Term(wire.TermMonths, field + ".termMonths", errors);
        return principal is null || rate is null || term is null ? null : new DecidedTerms(principal, rate, term);
    }

    private static Guid? ParseGuid(string text, string field, FieldErrors errors)
    {
        if (ApiCall.TryRouteId(text, out var id))
        {
            return id;
        }

        errors.Add(field, "must be a GUID");
        return null;
    }
}
