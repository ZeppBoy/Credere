using Credere.Core.Results;

namespace Credere.Api.Transport;

/// <summary>Every field-level problem found in one request, keyed by the camelCase request field.</summary>
internal sealed record RequestValidationError : DomainError
{
    internal RequestValidationError(IReadOnlyDictionary<string, string[]> errors)
        : base("validation", "One or more fields are invalid.")
    {
        Errors = errors;
    }

    internal IReadOnlyDictionary<string, string[]> Errors { get; }
}
