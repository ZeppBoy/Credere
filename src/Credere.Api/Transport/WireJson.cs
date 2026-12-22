using System.Text.Json;
using System.Text.Json.Serialization;

namespace Credere.Api.Transport;

/// <summary>
/// The JSON options for reading request bodies (docs/api.md, Conventions): <c>camelCase</c>, no unknown fields, no
/// null where a field is not nullable, and no numbers where a string is declared.
/// </summary>
internal static class WireJson
{
    internal static JsonSerializerOptions Options { get; } = Create();

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
            NumberHandling = JsonNumberHandling.Strict,
            AllowTrailingCommas = false,
            ReadCommentHandling = JsonCommentHandling.Disallow,
        };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}
