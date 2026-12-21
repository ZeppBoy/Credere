using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Credere.Api.OpenApi;

/// <summary>
/// Adds the title, the version and the JWT bearer scheme that every endpoint under <c>/api/v1</c> requires
/// (<c>docs/api.md</c>, Authorization). Per-operation scope requirements come with the endpoints.
/// </summary>
internal sealed class CredereDocumentTransformer : IOpenApiDocumentTransformer
{
    public Task TransformAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        document.Info = new OpenApiInfo
        {
            Title = "Credere API",
            Version = "v1",
            Description = "HTTP API of the Credere banker workbench. The wire contract is docs/api.md.",
        };

        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes[CredereOpenApiExtensions.BearerSchemeName] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description = "A JWT access token whose scope claim carries the permissions listed in docs/api.md.",
        };

        return Task.CompletedTask;
    }
}
