namespace Credere.Api.Composition;

/// <summary>Endpoint routing composition for the API host.</summary>
public static class EndpointsExtensions
{
    /// <summary>
    /// Maps the <c>/api/v1</c> workflow and document endpoints described in <c>docs/api.md</c>.
    /// </summary>
    /// <remarks>Planned (M3-06, M3-07). The method is empty until then so that <c>Program.cs</c> is edited only once.</remarks>
    /// <param name="endpoints">The route builder to map into.</param>
    /// <returns>The same route builder.</returns>
    public static IEndpointRouteBuilder MapCredereEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        return endpoints;
    }
}
