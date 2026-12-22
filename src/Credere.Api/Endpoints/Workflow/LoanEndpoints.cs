using Credere.Api.Auth;
using Credere.Api.Transport;
using Credere.Modules.Servicing;
using Credere.Modules.Servicing.Application.Commands.Activate;
using Credere.Modules.Servicing.Application.Commands.ExecutePayoff;
using Credere.Modules.Servicing.Application.Commands.RecordPayment;
using Credere.Modules.Servicing.Application.Queries.ListLoans;
using Credere.Modules.Servicing.Application.Queries.QuotePayoff;
using Credere.Modules.Servicing.Contracts;
using Microsoft.AspNetCore.Http.HttpResults;
using Wire = Credere.Api.Transport.Wire;

namespace Credere.Api.Endpoints.Workflow;

/// <summary>The loan endpoints of docs/api.md: reads, activation, payments and payoff.</summary>
internal static class LoanEndpoints
{
    internal static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/loans", ListAsync)
            .WithName("ListLoans")
            .DescribePaging()
            .DescribeQuery("state", "Filter by loan state. Repeat the parameter to match several.", repeatable: true)
            .DescribeQuery("product", "Filter by product code.")
            .DescribeQuery("disbursedFrom", "Only loans disbursed on or after this date, yyyy-MM-dd.")
            .DescribeQuery("disbursedTo", "Only loans disbursed on or before this date, yyyy-MM-dd.")
            .RequireAuthorization(CredereScopes.LoansRead);
        api.MapGet("/loans/{id}", GetAsync)
            .WithName("GetLoan")
            .DescribeNotFound()
            .RequireAuthorization(CredereScopes.LoansRead);
        api.MapGet("/loans/{id}/schedule", GetScheduleAsync)
            .WithName("GetLoanSchedule")
            .DescribeNotFound()
            .RequireAuthorization(CredereScopes.LoansRead);
        api.MapGet("/loans/{id}/timeline", GetTimelineAsync)
            .WithName("GetLoanTimeline")
            .DescribePaging()
            .DescribeNotFound()
            .RequireAuthorization(CredereScopes.LoansRead);
        api.MapPost("/loans/{id}/activation", ActivateAsync)
            .WithName("ActivateLoan")
            .DescribeCommand<Wire.ActivateRequest>()
            .DescribeNotFound()
            .RequireAuthorization(CredereScopes.LoansActivate);
        api.MapPost("/loans/{id}/payments", RecordPaymentAsync)
            .WithName("RecordPayment")
            .DescribeCommand<Wire.RecordPaymentRequest>()
            .DescribeNotFound()
            .RequireAuthorization(CredereScopes.LoansPayments);
        api.MapGet("/loans/{id}/payoff-quote", QuotePayoffAsync)
            .WithName("QuotePayoff")
            .DescribeQuery("payoffDate", "The date to quote the payoff for, yyyy-MM-dd.", required: true)
            .DescribeNotFound()
            .RequireAuthorization(CredereScopes.LoansRead);
        api.MapPost("/loans/{id}/payoff", ExecutePayoffAsync)
            .WithName("ExecutePayoff")
            .DescribeCommand<Wire.ExecutePayoffRequest>()
            .DescribeNotFound()
            .RequireAuthorization(CredereScopes.LoansPayoff);
    }

    private static async Task<Results<Ok<Wire.Page<Wire.LoanSummary>>, ProblemHttpResult>> ListAsync(
        HttpContext http, IServicingModule servicing, CancellationToken cancellationToken)
    {
        var call = ApiCall.From(http);
        var page = PageQuery.Read(http.Request.Query);
        if (!page.IsSuccess)
        {
            return call.Problem(page.Error);
        }

        var query = new QueryReader(http.Request.Query);
        var states = query.EnumList<LoanState>("state");
        var product = query.Text("product");
        var from = query.Date("disbursedFrom");
        var to = query.Date("disbursedTo");
        if (query.Error is not null)
        {
            return call.Problem(query.Error);
        }

        var filters = new LoanListFilters(states, product, from, to, page.Value.FacadeLimit, page.Value.Offset);
        var result = await servicing.ListAsync(filters, cancellationToken).ConfigureAwait(false);
        return result.IsSuccess
            ? TypedResults.Ok(page.Value.ToPage(result.Value, WireMap.LoanSummary))
            : call.Problem(result.Error);
    }

    private static async Task<Results<Ok<Wire.Loan>, ProblemHttpResult>> GetAsync(
        string id, HttpContext http, IServicingModule servicing, CancellationToken cancellationToken)
    {
        var call = ApiCall.From(http);
        if (!ApiCall.TryRouteId(id, out var guid))
        {
            return call.NotFound();
        }

        var view = await servicing.GetAsync(new LoanId(guid), cancellationToken).ConfigureAwait(false);
        return view is null ? call.NotFound() : TypedResults.Ok(WireMap.Loan(view));
    }

    private static async Task<Results<Ok<Wire.Schedule>, ProblemHttpResult>> GetScheduleAsync(
        string id, HttpContext http, IServicingModule servicing, CancellationToken cancellationToken)
    {
        var call = ApiCall.From(http);
        if (!ApiCall.TryRouteId(id, out var guid))
        {
            return call.NotFound();
        }

        var schedule = await servicing.GetScheduleAsync(new LoanId(guid), cancellationToken).ConfigureAwait(false);
        return schedule is null ? call.NotFound() : TypedResults.Ok(WireMap.Schedule(schedule));
    }

    private static async Task<Results<Ok<Wire.Page<Wire.TimelineEntry>>, ProblemHttpResult>> GetTimelineAsync(
        string id, HttpContext http, IServicingModule servicing, CancellationToken cancellationToken)
    {
        var call = ApiCall.From(http);
        if (!ApiCall.TryRouteId(id, out var guid))
        {
            return call.NotFound();
        }

        var page = PageQuery.Read(http.Request.Query);
        if (!page.IsSuccess)
        {
            return call.Problem(page.Error);
        }

        var result = await servicing
            .GetLoanTimelineAsync(new LoanId(guid), page.Value.FacadeLimit, page.Value.Offset, cancellationToken)
            .ConfigureAwait(false);
        return result.IsSuccess
            ? TypedResults.Ok(page.Value.ToPage(result.Value, WireMap.Timeline))
            : call.Problem(result.Error);
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> ActivateAsync(
        string id, HttpContext http, IServicingModule servicing, CancellationToken cancellationToken)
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

        var body = await call.ReadBodyAsync<Wire.ActivateRequest>(cancellationToken).ConfigureAwait(false);
        if (!body.IsSuccess)
        {
            return call.Problem(body.Error);
        }

        var errors = new FieldErrors();
        var effectiveDate = WireParse.Date(body.Value.EffectiveDate, "effectiveDate", errors);
        if (errors.Any)
        {
            return call.Problem(errors.ToError());
        }

        var command = new Activate(key.Value, new LoanId(guid), effectiveDate!.Value, call.CorrelationId);
        var result = await servicing.ActivateAsync(command, cancellationToken).ConfigureAwait(false);
        return result.IsSuccess ? TypedResults.NoContent() : call.Problem(result.Error);
    }

    private static async Task<Results<Ok<Wire.Payment>, ProblemHttpResult>> RecordPaymentAsync(
        string id, HttpContext http, IServicingModule servicing, CancellationToken cancellationToken)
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

        var body = await call.ReadBodyAsync<Wire.RecordPaymentRequest>(cancellationToken).ConfigureAwait(false);
        if (!body.IsSuccess)
        {
            return call.Problem(body.Error);
        }

        var errors = new FieldErrors();
        var amount = WireParse.Money(body.Value.Amount, "amount", errors);
        var effectiveDate = WireParse.Date(body.Value.EffectiveDate, "effectiveDate", errors);
        if (errors.Any)
        {
            return call.Problem(errors.ToError());
        }

        var command = new RecordPayment(key.Value, new LoanId(guid), amount!, effectiveDate!.Value, call.CorrelationId);
        var result = await servicing.RecordPaymentAsync(command, cancellationToken).ConfigureAwait(false);
        return result.IsSuccess
            ? TypedResults.Ok(WireMap.Payment(result.Value))
            : call.Problem(result.Error);
    }

    private static async Task<Results<Ok<Wire.PayoffQuote>, ProblemHttpResult>> QuotePayoffAsync(
        string id, HttpContext http, IServicingModule servicing, CancellationToken cancellationToken)
    {
        var call = ApiCall.From(http);
        if (!ApiCall.TryRouteId(id, out var guid))
        {
            return call.NotFound();
        }

        var errors = new FieldErrors();
        var payoffDate = WireParse.Date(http.Request.Query["payoffDate"].ToString(), "payoffDate", errors);
        if (errors.Any)
        {
            return call.Problem(errors.ToError());
        }

        var result = await servicing
            .QuotePayoffAsync(new QuotePayoff(new LoanId(guid), payoffDate!.Value), cancellationToken)
            .ConfigureAwait(false);
        return result.IsSuccess
            ? TypedResults.Ok(WireMap.Quote(result.Value))
            : call.Problem(result.Error);
    }

    private static async Task<Results<Ok<Wire.PayoffResult>, ProblemHttpResult>> ExecutePayoffAsync(
        string id, HttpContext http, IServicingModule servicing, CancellationToken cancellationToken)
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

        var body = await call.ReadBodyAsync<Wire.ExecutePayoffRequest>(cancellationToken).ConfigureAwait(false);
        if (!body.IsSuccess)
        {
            return call.Problem(body.Error);
        }

        var errors = new FieldErrors();
        var payoffDate = WireParse.Date(body.Value.PayoffDate, "payoffDate", errors);
        var quotedTotal = WireParse.Money(body.Value.QuotedTotal, "quotedTotal", errors);
        if (errors.Any)
        {
            return call.Problem(errors.ToError());
        }

        var command = new ExecutePayoff(key.Value, new LoanId(guid), payoffDate!.Value, quotedTotal!, call.CorrelationId);
        var result = await servicing.ExecutePayoffAsync(command, cancellationToken).ConfigureAwait(false);
        return result.IsSuccess
            ? TypedResults.Ok(WireMap.Payoff(result.Value))
            : call.Problem(result.Error);
    }
}
