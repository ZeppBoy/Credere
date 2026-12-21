namespace Credere.Api.OpenApi;

/// <summary>OpenAPI registration for the API host.</summary>
public static class CredereOpenApiExtensions
{
    /// <summary>The name of the bearer security scheme declared in the OpenAPI description.</summary>
    public const string BearerSchemeName = "Bearer";

    /// <summary>
    /// Registers the OpenAPI document that <c>docs/openapi/credere-api.json</c> is generated from.
    /// </summary>
    /// <param name="services">The service collection to register into.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection AddCredereOpenApi(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddOpenApi(options => options.AddDocumentTransformer<CredereDocumentTransformer>());
        return services;
    }
}
