using Credere.Core.Rates;
using Credere.Core.Results;
using Credere.Modules.Servicing.Infrastructure;

namespace Credere.Modules.Servicing.Application.Commands.AccrueInterest;

internal sealed class AccrueInterestHandler(LoanCommandHandler loans, IInterestCalculator calculator)
{
    internal Task<Result<AccrualResult, DomainError>> HandleAsync(AccrueInterest command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return loans.HandleAsync(
            ReceiptHandler.AccrueInterest, command.CommandId, command.Id, command.BusinessDate, "businessDate",
            loan => loan.AccrueInterest(command, calculator), cancellationToken, reconcileConflict: true);
    }
}
