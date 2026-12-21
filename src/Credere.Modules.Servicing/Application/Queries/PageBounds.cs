using Credere.Core.Results;

namespace Credere.Modules.Servicing.Application.Queries;

internal static class PageBounds
{
    internal static ValidationError? Validate(int limit, int offset) => (limit, offset) switch
    {
        ( < 1 or > 101, _) => new ValidationError("limit", "Must be between 1 and 101."),
        (_, < 0) => new ValidationError("offset", "Must be non-negative."),
        _ => null,
    };
}
