using Credere.Core.Results;
using Credere.Modules.Servicing.Contracts;
using Credere.Modules.Servicing.Infrastructure;

namespace Credere.Modules.Servicing.Application.Queries.ListDisbursementIntents;

internal sealed class ListDisbursementIntentsHandler(ServicingReader reader)
{
    internal async Task<Result<IReadOnlyList<DisbursementIntentView>, DomainError>> HandleAsync(
        DisbursementIntentFilters filters, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filters);
        if (PageBounds.Validate(filters.Limit, filters.Offset) is { } error)
        {
            return Result<IReadOnlyList<DisbursementIntentView>, DomainError>.Failure(error);
        }

        var page = await reader.ListIntentsAsync(filters, cancellationToken).ConfigureAwait(false);
        return Result<IReadOnlyList<DisbursementIntentView>, DomainError>.Success(page);
    }
}
