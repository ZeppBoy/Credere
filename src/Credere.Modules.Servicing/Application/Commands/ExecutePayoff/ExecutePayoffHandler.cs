using Credere.Core.Rates;
using Credere.Core.Results;
using Credere.Modules.Servicing.Contracts;
using Credere.Modules.Servicing.Infrastructure;

namespace Credere.Modules.Servicing.Application.Commands.ExecutePayoff;

internal sealed class ExecutePayoffHandler(LoanCommandHandler loans, IInterestCalculator calculator)
{
    internal Task<Result<PayoffResult, DomainError>> HandleAsync(ExecutePayoff command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return loans.HandleAsync(
            ReceiptHandler.ExecutePayoff, command.CommandId, command.Id, command.PayoffDate, "payoffDate",
            loan => loan.ExecutePayoff(command, new PaymentId(Guid.NewGuid()), calculator), cancellationToken);
    }
}
