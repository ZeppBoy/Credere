using Credere.Api.Transport.Wire;
using Credere.Core.Results;
using Credere.Modules.Origination.Contracts;
using Credere.Modules.Servicing.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using CoreNotFound = Credere.Core.Results.NotFound;

namespace Credere.Api.Transport;

/// <summary>Maps a <see cref="DomainError"/> to one RFC 9457 problem response (docs/api.md, Errors; ADR-0006).</summary>
internal static class ProblemMapper
{
    internal static ProblemHttpResult ToProblem(DomainError error, Guid correlationId, ILogger logger, HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(request);

        var status = StatusOf(error);
        if (status == StatusCodes.Status500InternalServerError)
        {
            ApiLog.Unmapped(logger, error.Code, request.Method, request.Path, correlationId);
            return Build(StatusCodes.Status500InternalServerError, "internal-error", "Internal error", detail: null, correlationId);
        }

        var problem = Build(status, error.Code, TitleOf(error), error is RequestValidationError ? null : error.Message, correlationId);
        var extensions = problem.ProblemDetails.Extensions;
        switch (error)
        {
            case RequestValidationError validation:
                extensions["errors"] = validation.Errors;
                break;
            case ValidationError single:
                extensions["errors"] = new Dictionary<string, string[]>
                {
                    [FieldErrors.CamelCase(single.Field)] = [single.Reason],
                };
                break;
            case StaleTermsVersion stale:
                extensions["expected"] = stale.Expected;
                extensions["actual"] = stale.Actual;
                break;
            case PayoffQuoteStale payoff:
                extensions["quotedTotal"] = WireMap.Money(payoff.QuotedTotal);
                extensions["currentTotal"] = WireMap.Money(payoff.CurrentTotal);
                break;
        }

        return problem;
    }

    /// <summary>A problem for the cases that need no domain error: an unknown route id, or a failure the filter reports.</summary>
    internal static ProblemHttpResult UnknownResource(Guid correlationId) =>
        Build(StatusCodes.Status404NotFound, "not-found", "Not found", "The resource does not exist.", correlationId);

    private static int StatusOf(DomainError error) => error switch
    {
        BadRequestError or ValidationError or RequestValidationError => StatusCodes.Status400BadRequest,
        CoreNotFound => StatusCodes.Status404NotFound,
        ConcurrencyConflict => StatusCodes.Status409Conflict,
        InvalidStateTransition or ConflictingTerms or StaleTermsVersion or PayoffQuoteStale => StatusCodes.Status422UnprocessableEntity,
        _ => StatusCodes.Status500InternalServerError,
    };

    private static string TitleOf(DomainError error) => error switch
    {
        ValidationError or RequestValidationError => "Validation failed",
        _ => Humanize(error.Code),
    };

    private static string Humanize(string code)
    {
        var words = code.Replace('-', ' ');
        return words.Length == 0 ? words : char.ToUpperInvariant(words[0]) + words[1..];
    }

    private static ProblemHttpResult Build(int status, string code, string title, string? detail, Guid correlationId)
    {
        var problem = new ProblemDetails
        {
            Type = "urn:credere:error:" + code,
            Title = title,
            Status = status,
            Detail = detail,
        };
        problem.Extensions["code"] = code;
        problem.Extensions["correlationId"] = correlationId;
        return TypedResults.Problem(problem);
    }
}
