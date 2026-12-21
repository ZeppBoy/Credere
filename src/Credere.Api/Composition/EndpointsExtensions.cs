using Credere.Api.Endpoints.Workflow;
using Credere.Api.Transport;

namespace Credere.Api.Composition;

/// <summary>Endpoint routing composition for the API host.</summary>
public static class EndpointsExtensions
{
    /// <summary>The base path of every endpoint of <c>docs/api.md</c>, except <c>/health</c> and the OpenAPI document.</summary>
    public const string BasePath = "/api/v1";

    /// <summary>
    /// Maps the <c>/api/v1</c> workflow and document endpoints described in <c>docs/api.md</c>.
    /// </summary>
    /// <remarks>
    /// Implemented (M3-06): applications, disbursement intents and loans. Planned (M3-07): documents. Acceptance of terms
    /// waits for M3-F2 (#143), which adds the disbursement date it needs to <c>AcceptTerms</c>.
    /// </remarks>
    /// <param name="endpoints">The route builder to map into.</param>
    /// <returns>The same route builder.</returns>
    public static IEndpointRouteBuilder MapCredereEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        // Every endpoint of the group requires an authenticated caller; each route adds the policy of its scope.
        var api = endpoints.MapGroup(BasePath)
            .RequireAuthorization()
            .AddEndpointFilter<ApiEndpointFilter>()
            .DescribeCorrelationId()
            .ProducesBodyless(StatusCodes.Status401Unauthorized)
            .ProducesBodyless(StatusCodes.Status403Forbidden)
            .ProducesProblemBody(StatusCodes.Status500InternalServerError);
        WorkflowEndpoints.Map(api);
        return endpoints;
    }
}
