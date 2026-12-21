using Credere.Core.Results;
using Credere.Modules.Servicing.Application.Queries.GetLoan;
using Credere.Modules.Servicing.Infrastructure;

namespace Credere.Modules.Servicing.Application.Queries.ListLoans;

internal sealed class ListLoansHandler(ServicingReader reader)
{
    internal async Task<Result<IReadOnlyList<LoanView>, DomainError>> HandleAsync(
        LoanListFilters filters, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filters);
        if (PageBounds.Validate(filters.Limit, filters.Offset) is { } error)
        {
            return Result<IReadOnlyList<LoanView>, DomainError>.Failure(error);
        }

        var page = await reader.ListLoansAsync(filters, cancellationToken).ConfigureAwait(false);
        return Result<IReadOnlyList<LoanView>, DomainError>.Success(page);
    }
}
