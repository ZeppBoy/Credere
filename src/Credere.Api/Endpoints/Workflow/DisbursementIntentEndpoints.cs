using Credere.Api.Auth;
using Credere.Api.Transport;
using Credere.Modules.Servicing;
using Credere.Modules.Servicing.Application.Commands.Disburse;
using Credere.Modules.Servicing.Application.Queries.ListDisbursementIntents;
using Credere.Modules.Servicing.Contracts;
using Microsoft.AspNetCore.Http.HttpResults;
using Wire = Credere.Api.Transport.Wire;

namespace Credere.Api.Endpoints.Workflow;

/// <summary>
/// The disbursement-intent endpoints of docs/api.md. An intent is created by the host's delivery of
/// <c>ApplicationAccepted</c>, never by an endpoint.
/// </summary>
internal static class DisbursementIntentEndpoints
{
    internal static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/disbursement-intents", ListAsync)
            .WithName("ListDisbursementIntents")
            .DescribePaging()
            .DescribeQuery("state", "Filter by intent state: Pending or Disbursed.")
            .DescribeQuery("sourceReference", "The application id the intent came from. This is how an application finds its intent.")
            .RequireAuthorization(CredereScopes.LoansRead);
        api.MapGet("/disbursement-intents/{id}", GetAsync)
            .WithName("GetDisbursementIntent")
            .DescribeNotFound()
            .RequireAuthorization(CredereScopes.LoansRead);
        api.MapPost("/disbursement-intents/{id}/disbursement", DisburseAsync)
            .WithName("DisburseLoan")
            .DescribeCommand<Wire.DisburseRequest>()
            .DescribeNotFound()
            .RequireAuthorization(CredereScopes.LoansDisburse);
    }

    private static async Task<Results<Ok<Wire.Page<Wire.DisbursementIntent>>, ProblemHttpResult>> ListAsync(
        HttpContext http, IServicingModule servicing, CancellationToken cancellationToken)
    {
        var call = ApiCall.From(http);
        var page = PageQuery.Read(http.Request.Query);
        if (!page.IsSuccess)
        {
            return call.Problem(page.Error);
        }

        var query = new QueryReader(http.Request.Query);
        var state = query.EnumValue<DisbursementIntentState>("state");
        var source = query.Id("sourceReference");
        if (query.Error is not null)
        {
            return call.Problem(query.Error);
        }

        var filters = new DisbursementIntentFilters(state, source, page.Value.FacadeLimit, page.Value.Offset);
        var result = await servicing.ListDisbursementIntentsAsync(filters, cancellationToken).ConfigureAwait(false);
        return result.IsSuccess
            ? TypedResults.Ok(page.Value.ToPage(result.Value, WireMap.Intent))
            : call.Problem(result.Error);
    }

    private static async Task<Results<Ok<Wire.DisbursementIntent>, ProblemHttpResult>> GetAsync(
        string id, HttpContext http, IServicingModule servicing, CancellationToken cancellationToken)
    {
        var call = ApiCall.From(http);
        if (!ApiCall.TryRouteId(id, out var guid))
        {
            return call.NotFound();
        }

        var view = await servicing.GetDisbursementIntentAsync(new DisbursementIntentId(guid), cancellationToken).ConfigureAwait(false);
        return view is null ? call.NotFound() : TypedResults.Ok(WireMap.Intent(view));
    }

    private static async Task<Results<Created<Wire.LoanCreated>, ProblemHttpResult>> DisburseAsync(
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

        var body = await call.ReadBodyAsync<Wire.DisburseRequest>(cancellationToken).ConfigureAwait(false);
        if (!body.IsSuccess)
        {
            return call.Problem(body.Error);
        }

        var errors = new FieldErrors();
        var disbursementDate = WireParse.Date(body.Value.DisbursementDate, "disbursementDate", errors);
        var firstPaymentDate = WireParse.Date(body.Value.FirstPaymentDate, "firstPaymentDate", errors);
        if (errors.Any)
        {
            return call.Problem(errors.ToError());
        }

        var command = new Disburse(
            key.Value, new DisbursementIntentId(guid), disbursementDate!.Value, firstPaymentDate!.Value, call.CorrelationId);
        var result = await servicing.DisburseAsync(command, cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return call.Problem(result.Error);
        }

        var loanId = WireMap.Id(result.Value.Value);
        return TypedResults.Created($"/api/v1/loans/{loanId}", new Wire.LoanCreated(loanId));
    }
}
