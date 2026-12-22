using System.Text.Json.Serialization;

namespace Credere.Api.Transport.Wire;

/// <summary>
/// The <c>application/problem+json</c> body of every failure (RFC 9457; docs/api.md, Errors). Only <c>errors</c>,
/// <c>expected</c>, <c>actual</c>, <c>quotedTotal</c> and <c>currentTotal</c> are ever absent, and each appears only
/// with the code that defines it.
/// </summary>
/// <param name="Type">The error type, <c>urn:credere:error:&lt;code&gt;</c>.</param>
/// <param name="Title">A short summary of the error type.</param>
/// <param name="Status">The HTTP status.</param>
/// <param name="Code">The <c>DomainError.Code</c>, or <c>bad-request</c>, <c>forbidden</c> or <c>internal-error</c>.</param>
/// <param name="CorrelationId">The request's correlation id, also in the <c>X-Correlation-Id</c> header.</param>
/// <param name="Detail">A message without personal data. Absent on a 500.</param>
/// <param name="Errors">On a 400 with code <c>validation</c>: the messages by camelCase request field.</param>
/// <param name="Expected">With <c>stale-terms-version</c>: the current terms version.</param>
/// <param name="Actual">With <c>stale-terms-version</c>: the version the caller sent.</param>
/// <param name="QuotedTotal">With <c>payoff-quote-stale</c>: the total the caller quoted.</param>
/// <param name="CurrentTotal">With <c>payoff-quote-stale</c>: the loan's current payoff total.</param>
[JsonNumberHandling(JsonNumberHandling.Strict)]
public sealed record Problem(
    string Type,
    string Title,
    int Status,
    string Code,
    string CorrelationId,
    string? Detail = null,
    IReadOnlyDictionary<string, string[]>? Errors = null,
    int? Expected = null,
    int? Actual = null,
    Money? QuotedTotal = null,
    Money? CurrentTotal = null);
