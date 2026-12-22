using System.Globalization;
using Credere.Core.Results;
using Microsoft.AspNetCore.Http;

namespace Credere.Api.Transport;

/// <summary>
/// Runs around every workflow endpoint: it sets <c>Cache-Control: private, no-store</c>, reads or creates the correlation
/// id and echoes it, and turns an unexpected exception into a 500 problem that carries only the correlation id.
/// </summary>
internal sealed class ApiEndpointFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var http = context.HttpContext;
        http.Response.Headers.CacheControl = "private, no-store";

        var supplied = http.Request.Headers[ApiCall.CorrelationIdHeader];
        var valid = supplied.Count == 0
            || (supplied.Count == 1 && Guid.TryParseExact(supplied[0], "D", out var parsed) && parsed != Guid.Empty);
        var correlationId = supplied.Count == 1 && valid ? Guid.ParseExact(supplied[0]!, "D") : Guid.NewGuid();
        http.Response.Headers[ApiCall.CorrelationIdHeader] = correlationId.ToString("D", CultureInfo.InvariantCulture);
        var call = ApiCall.Create(http, correlationId);

        if (!valid)
        {
            return call.Problem(new BadRequestError($"The {ApiCall.CorrelationIdHeader} header must hold a GUID."));
        }

        try
        {
            return await next(context).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (http.RequestAborted.IsCancellationRequested)
        {
            // The client went away: not a failure to report.
            throw;
        }
        catch (Exception exception)
        {
            // Logged with the correlation id and mapped to a 500 that shows nothing else (AGENTS.md section 5).
            return call.Unhandled(exception);
        }
    }
}
