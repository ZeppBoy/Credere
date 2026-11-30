using Credere.Core.Results;
using Credere.Modules.Servicing.Contracts;
using Credere.Modules.Servicing.Domain;
using NodaTime;

namespace Credere.Modules.Servicing.Application.Commands;

/// <summary>Applies a loan command and stages its state, history and integration events together.</summary>
internal sealed class LoanCommandHandler(ServicingCommandRunner runner)
{
    internal Task<Result<T, DomainError>> HandleAsync<T>(
        string handler,
        Guid commandId,
        LoanId id,
        LocalDate date,
        string dateField,
        Func<Loan, Result<T, DomainError>> apply,
        CancellationToken cancellationToken,
        bool reconcileConflict = false) =>
        runner.RunAsync(
            handler, commandId, nameof(Loan), id.Value,
            async (repository, token) =>
            {
                var error = BusinessDates.Validate(date, dateField);
                if (error is not null)
                {
                    return Result<T, DomainError>.Failure(error);
                }

                var loan = await repository.FindLoanAsync(id, token).ConfigureAwait(false);
                if (loan is null)
                {
                    return Result<T, DomainError>.Failure(new NotFound(nameof(Loan), id.Value));
                }

                var result = apply(loan);
                if (result.IsSuccess && loan.UncommittedEvents.Count != 0)
                {
                    repository.UpdateLoan(loan);
                    foreach (var @event in loan.UncommittedEvents)
                    {
                        if (LoanIntegrationEvents.Map(@event) is { } outgoing)
                        {
                            repository.Enqueue(outgoing);
                        }
                    }
                }

                return result;
            },
            cancellationToken, reconcileConflict);
}
