using Credere.Core.Rates;
using Credere.Core.Results;
using Credere.Modules.Servicing.Domain;
using Credere.Modules.Servicing.Infrastructure;

namespace Credere.Modules.Servicing.Application.Queries.QuotePayoff;

internal sealed class QuotePayoffHandler(ServicingRepository repository, IInterestCalculator calculator)
{
    internal async Task<Result<PayoffQuote, DomainError>> HandleAsync(QuotePayoff query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var error = BusinessDates.Validate(query.PayoffDate, "payoffDate");
        if (error is not null)
        {
            return Result<PayoffQuote, DomainError>.Failure(error);
        }

        var loan = await repository.FindLoanAsync(query.Id, cancellationToken).ConfigureAwait(false);
        return loan is null
            ? Result<PayoffQuote, DomainError>.Failure(new NotFound(nameof(Loan), query.Id.Value))
            : loan.QuotePayoff(query, calculator);
    }
}
