using Credere.Core.Results;
using Credere.Modules.Servicing.Infrastructure;

namespace Credere.Modules.Servicing.Application.Commands.Recover;

internal sealed class RecoverHandler(LoanCommandHandler loans)
{
    internal Task<Result<Unit, DomainError>> HandleAsync(Recover command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return loans.HandleAsync(
            ReceiptHandler.Recover, command.CommandId, command.Id, command.BusinessDate, "businessDate",
            loan => loan.Recover(command), cancellationToken);
    }
}
