using System.Text.Json;
using Credere.Core.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Credere.Api.Transport;

/// <summary>
/// The per-request context of a workflow endpoint: the correlation id, the idempotency key, the body and the
/// problem responses. <see cref="ApiEndpointFilter"/> creates it before the endpoint runs.
/// </summary>
internal sealed class ApiCall
{
    internal const string IdempotencyKeyHeader = "Idempotency-Key";
    internal const string CorrelationIdHeader = "X-Correlation-Id";
    private const string ItemKey = "Credere.ApiCall";
    private const int MaximumBodyBytes = 64 * 1024;

    private readonly HttpContext _http;
    private readonly ILogger _logger;

    private ApiCall(HttpContext http, Guid correlationId, ILogger logger)
    {
        _http = http;
        CorrelationId = correlationId;
        _logger = logger;
    }

    /// <summary>The id that ties the request to the command and to every log line and problem it produces.</summary>
    internal Guid CorrelationId { get; }

    internal static ApiCall Create(HttpContext http, Guid correlationId)
    {
        var logger = http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Credere.Api.Workflow");
        var call = new ApiCall(http, correlationId, logger);
        http.Items[ItemKey] = call;
        return call;
    }

    internal static ApiCall From(HttpContext http) =>
        http.Items[ItemKey] as ApiCall
        ?? throw new InvalidOperationException("The endpoint ran without ApiEndpointFilter.");

    /// <summary>Reads the <c>Idempotency-Key</c> header that becomes the command's <c>CommandId</c> (ADR-0007).</summary>
    internal Result<Guid, DomainError> IdempotencyKey()
    {
        var values = _http.Request.Headers[IdempotencyKeyHeader];
        if (values.Count == 1 && Guid.TryParseExact(values[0], "D", out var key) && key != Guid.Empty)
        {
            return Result<Guid, DomainError>.Success(key);
        }

        return Result<Guid, DomainError>.Failure(
            new BadRequestError($"The {IdempotencyKeyHeader} header is required and must hold a GUID."));
    }

    /// <summary>Reads the JSON request body into <typeparamref name="T"/>, with the options of <see cref="WireJson"/>.</summary>
    internal async Task<Result<T, DomainError>> ReadBodyAsync<T>(CancellationToken cancellationToken)
        where T : class
    {
        var request = _http.Request;
        if (!request.HasJsonContentType())
        {
            return Failure<T>("The request body must be JSON with the content type application/json.");
        }

        _http.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>()?.MaxRequestBodySize = MaximumBodyBytes;
        try
        {
            var body = await JsonSerializer.DeserializeAsync<T>(request.Body, WireJson.Options, cancellationToken).ConfigureAwait(false);
            return body is null
                ? Failure<T>("The request body is required.")
                : Result<T, DomainError>.Success(body);
        }
        catch (JsonException exception)
        {
            // The path names the field and nothing else, so the message holds no request data.
            var where = string.IsNullOrEmpty(exception.Path) || exception.Path == "$" ? "the body" : exception.Path;
            return Failure<T>($"The request body is malformed, or a field is missing, unknown or of the wrong type: {where}.");
        }
        catch (BadHttpRequestException)
        {
            return Failure<T>("The request body is too large.");
        }
    }

    /// <summary>Parses a route id. A value that is not a GUID is a 404, never a 400, so a route id has one outcome.</summary>
    internal static bool TryRouteId(string? text, out Guid id) =>
        Guid.TryParseExact(text, "D", out id) && id != Guid.Empty;

    internal ProblemHttpResult Problem(DomainError error) =>
        ProblemMapper.ToProblem(error, CorrelationId, _logger, _http.Request);

    internal ProblemHttpResult NotFound() => ProblemMapper.UnknownResource(CorrelationId);

    internal ProblemHttpResult Unhandled(Exception exception)
    {
        ApiLog.Unhandled(_logger, exception, _http.Request.Method, _http.Request.Path, CorrelationId);
        return ProblemMapper.ToProblem(new UnhandledError(), CorrelationId, _logger, _http.Request);
    }

    private static Result<T, DomainError> Failure<T>(string message) =>
        Result<T, DomainError>.Failure(new BadRequestError(message));

    private sealed record UnhandledError() : DomainError("unhandled", "An unhandled exception.");
}
