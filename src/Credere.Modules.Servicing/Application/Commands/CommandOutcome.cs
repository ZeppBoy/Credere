using System.Text.Json;
using Credere.Core.Results;
using Credere.Modules.Servicing.Contracts;
using Credere.Modules.Servicing.Infrastructure.Serialization;

namespace Credere.Modules.Servicing.Application.Commands;

/// <summary>The stored result of a completed command (ADR-0007).</summary>
internal sealed record CommandOutcome(string Kind, JsonElement Payload)
{
    internal static string Serialize<T>(Result<T, DomainError> outcome)
    {
        var options = ServicingJson.Options;
        var receipt = outcome.IsSuccess
            ? new CommandOutcome("success", JsonSerializer.SerializeToElement(outcome.Value, options))
            : new CommandOutcome(
                outcome.Error.Code, JsonSerializer.SerializeToElement(outcome.Error, outcome.Error.GetType(), options));
        return JsonSerializer.Serialize(receipt, options);
    }

    internal static Result<T, DomainError> Deserialize<T>(string json)
    {
        var receipt = JsonSerializer.Deserialize<CommandOutcome>(json, ServicingJson.Options)
            ?? throw new JsonException("The command receipt is empty.");
        if (receipt.Kind == "success")
        {
            return Result<T, DomainError>.Success(receipt.Read<T>());
        }

        DomainError error = receipt.Kind switch
        {
            "validation" => receipt.Read<ValidationError>(),
            "not-found" => receipt.Read<NotFound>(),
            "invalid-state-transition" => receipt.Read<InvalidStateTransition>(),
            "conflicting-terms" => receipt.Read<ConflictingTerms>(),
            "payoff-quote-stale" => receipt.Read<PayoffQuoteStale>(),
            _ => throw new JsonException($"Unknown command receipt outcome '{receipt.Kind}'."),
        };
        return Result<T, DomainError>.Failure(error);
    }

    private T Read<T>() => Payload.Deserialize<T>(ServicingJson.Options)
        ?? throw new JsonException("The command receipt payload is empty.");
}
