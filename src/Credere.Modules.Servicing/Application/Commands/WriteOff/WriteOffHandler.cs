using Credere.Core.Rates;
using Credere.Core.Results;
using Credere.Modules.Servicing.Infrastructure;

namespace Credere.Modules.Servicing.Application.Commands.WriteOff;

internal sealed class WriteOffHandler(LoanCommandHandler loans, IInterestCalculator calculator)
{
    internal Task<Result<Unit, DomainError>> HandleAsync(WriteOff command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return loans.HandleAsync(
            ReceiptHandler.WriteOff, command.CommandId, command.Id, command.BusinessDate, "businessDate",
            loan => loan.WriteOff(command, calculator), cancellationToken);
    }
}
