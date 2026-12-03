using System.Text.Json;
using Credere.Core.Results;
using Credere.Modules.Servicing.Infrastructure.Serialization;

namespace Credere.Modules.Servicing.Application.Commands;

/// <summary>The stored result of a successful command (ADR-0007).</summary>
internal sealed record CommandOutcome(string Kind, JsonElement Payload)
{
    private const string Success = "success";

    internal static string Serialize<T>(T outcome)
    {
        var options = ServicingJson.Options;
        var receipt = new CommandOutcome(Success, JsonSerializer.SerializeToElement(outcome, options));
        return JsonSerializer.Serialize(receipt, options);
    }

    internal static Result<T, DomainError> Deserialize<T>(string json)
    {
        var receipt = JsonSerializer.Deserialize<CommandOutcome>(json, ServicingJson.Options)
            ?? throw new JsonException("The command receipt is empty.");
        if (receipt.Kind != Success)
        {
            throw new JsonException($"Unexpected command receipt outcome '{receipt.Kind}'.");
        }

        return Result<T, DomainError>.Success(receipt.Read<T>());
    }

    private T Read<T>() => Payload.Deserialize<T>(ServicingJson.Options)
        ?? throw new JsonException("The command receipt payload is empty.");
}
