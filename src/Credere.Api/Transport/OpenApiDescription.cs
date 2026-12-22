using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Credere.Api.Transport;

/// <summary>
/// Describes what the endpoints read by hand, so the OpenAPI document, and the TypeScript types made from it, show the
/// query parameters, the headers and the problem responses of docs/api.md. The endpoints bind none of these through
/// parameters, because a binding failure would not be a problem response.
/// </summary>
internal static class OpenApiDescription
{
    private const string Json = "application/json";

    /// <summary>Documents a failure status with the <see cref="Wire.Problem"/> body the endpoints really return.</summary>
    internal static TBuilder ProducesProblemBody<TBuilder>(this TBuilder builder, int status)
        where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(new ProducesResponseTypeMetadata(status, typeof(Wire.Problem), ["application/problem+json"]));

    /// <summary>Documents a failure status whose response has no body: the 401 and 403 of the authorization middleware.</summary>
    internal static TBuilder ProducesBodyless<TBuilder>(this TBuilder builder, int status)
        where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(new ProducesResponseTypeMetadata(status, typeof(void)));

    /// <summary>Adds the optional <c>X-Correlation-Id</c> header to every operation of a group.</summary>
    internal static TBuilder DescribeCorrelationId<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddOpenApiOperationTransformer((operation, _, _) =>
        {
            AddParameter(operation, ApiCall.CorrelationIdHeader, ParameterLocation.Header, JsonSchemaType.String, required: false,
                "An optional GUID that becomes the command's CorrelationId. The response always echoes one.");
            return Task.CompletedTask;
        });

    /// <summary>Adds the required <c>Idempotency-Key</c> header and the JSON body of a command.</summary>
    internal static RouteHandlerBuilder DescribeCommand<TBody>(this RouteHandlerBuilder builder)
        where TBody : class =>
        builder.Accepts<TBody>(Json)
            .DescribeCommandHeader()
            .ProducesProblemBody(StatusCodes.Status400BadRequest)
            .ProducesProblemBody(StatusCodes.Status409Conflict)
            .ProducesProblemBody(StatusCodes.Status422UnprocessableEntity);

    /// <summary>Adds the required <c>Idempotency-Key</c> header of a command that has no body.</summary>
    internal static RouteHandlerBuilder DescribeBodilessCommand(this RouteHandlerBuilder builder) =>
        builder.DescribeCommandHeader()
            .ProducesProblemBody(StatusCodes.Status400BadRequest)
            .ProducesProblemBody(StatusCodes.Status409Conflict)
            .ProducesProblemBody(StatusCodes.Status422UnprocessableEntity);

    /// <summary>Adds <c>limit</c> and <c>offset</c>.</summary>
    internal static RouteHandlerBuilder DescribePaging(this RouteHandlerBuilder builder) =>
        builder.ProducesProblemBody(StatusCodes.Status400BadRequest)
            .AddOpenApiOperationTransformer((operation, _, _) =>
            {
                AddParameter(operation, "limit", ParameterLocation.Query, JsonSchemaType.Integer, required: false,
                    $"The page size, 1 to {PageQuery.MaximumLimit}. Defaults to {PageQuery.DefaultLimit}.");
                AddParameter(operation, "offset", ParameterLocation.Query, JsonSchemaType.Integer, required: false,
                    "How many items to skip. Defaults to 0.");
                return Task.CompletedTask;
            });

    /// <summary>Adds one query parameter.</summary>
    internal static RouteHandlerBuilder DescribeQuery(
        this RouteHandlerBuilder builder, string name, string description, bool required = false, bool repeatable = false) =>
        builder.ProducesProblemBody(StatusCodes.Status400BadRequest)
            .AddOpenApiOperationTransformer((operation, _, _) =>
            {
                AddParameter(operation, name, ParameterLocation.Query, JsonSchemaType.String, required, description, repeatable);
                return Task.CompletedTask;
            });

    /// <summary>Documents the 404 of a route whose id can be unknown or malformed.</summary>
    internal static RouteHandlerBuilder DescribeNotFound(this RouteHandlerBuilder builder) =>
        builder.ProducesProblemBody(StatusCodes.Status404NotFound);

    private static RouteHandlerBuilder DescribeCommandHeader(this RouteHandlerBuilder builder) =>
        builder.AddOpenApiOperationTransformer((operation, _, _) =>
        {
            AddParameter(operation, ApiCall.IdempotencyKeyHeader, ParameterLocation.Header, JsonSchemaType.String, required: true,
                "A GUID that becomes the command's CommandId. A retry with the same key returns the original outcome.");
            return Task.CompletedTask;
        });

    private static void AddParameter(
        OpenApiOperation operation,
        string name,
        ParameterLocation location,
        JsonSchemaType type,
        bool required,
        string description,
        bool repeatable = false)
    {
        operation.Parameters ??= [];
        if (operation.Parameters.Any(existing => existing.Name == name && existing.In == location))
        {
            return;
        }

        OpenApiSchema schema = repeatable
            ? new OpenApiSchema { Type = JsonSchemaType.Array, Items = new OpenApiSchema { Type = type } }
            : new OpenApiSchema { Type = type };
        operation.Parameters.Add(new OpenApiParameter
        {
            Name = name,
            In = location,
            Required = required,
            Description = description,
            Schema = schema,
        });
    }
}
