using Credere.Core.Results;
using Credere.Modules.Servicing.Infrastructure;

namespace Credere.Modules.Servicing.Application.Commands.Restructure;

internal sealed class RestructureHandler(LoanCommandHandler loans)
{
    internal Task<Result<Unit, DomainError>> HandleAsync(Restructure command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return loans.HandleAsync(
            ReceiptHandler.Restructure, command.CommandId, command.Id, command.BusinessDate, "businessDate",
            loan => loan.Restructure(command), cancellationToken);
    }
}
