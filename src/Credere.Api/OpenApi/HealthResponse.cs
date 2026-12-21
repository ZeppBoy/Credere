namespace Credere.Api.OpenApi;

/// <summary>The body of the anonymous <c>/health</c> endpoint.</summary>
/// <param name="Status">Always <c>ok</c> while the host is serving requests.</param>
public sealed record HealthResponse(string Status);
