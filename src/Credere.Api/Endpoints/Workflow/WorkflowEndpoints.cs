
namespace Credere.Api.Endpoints.Workflow;

/// <summary>Maps the application, disbursement-intent and loan endpoints of docs/api.md into the <c>/api/v1</c> group.</summary>
internal static class WorkflowEndpoints
{
    internal static void Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        ApplicationEndpoints.Map(api);
        DisbursementIntentEndpoints.Map(api);
        LoanEndpoints.Map(api);
    }
}
