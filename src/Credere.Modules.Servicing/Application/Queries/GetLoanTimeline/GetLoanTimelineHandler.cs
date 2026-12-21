using Credere.Core.Results;
using Credere.Modules.Servicing.Contracts;
using Credere.Modules.Servicing.Infrastructure;

namespace Credere.Modules.Servicing.Application.Queries.GetLoanTimeline;

internal sealed class GetLoanTimelineHandler(ServicingReader reader)
{
    internal async Task<Result<IReadOnlyList<LoanTimelineEntry>, DomainError>> HandleAsync(
        LoanId id, int limit, int offset, CancellationToken cancellationToken)
    {
        if (PageBounds.Validate(limit, offset) is { } error)
        {
            return Result<IReadOnlyList<LoanTimelineEntry>, DomainError>.Failure(error);
        }

        var page = await reader.GetLoanTimelineAsync(id, limit, offset, cancellationToken).ConfigureAwait(false);
        if (page is null)
        {
            return Result<IReadOnlyList<LoanTimelineEntry>, DomainError>.Failure(new NotFound("Loan", id.Value));
        }

        return Result<IReadOnlyList<LoanTimelineEntry>, DomainError>.Success(page);
    }
}
