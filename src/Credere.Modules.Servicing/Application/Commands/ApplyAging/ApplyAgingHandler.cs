using Credere.Core.Results;
using Credere.Modules.Servicing.Infrastructure;

namespace Credere.Modules.Servicing.Application.Commands.ApplyAging;

internal sealed class ApplyAgingHandler(LoanCommandHandler loans)
{
    internal Task<Result<AgingResult, DomainError>> HandleAsync(ApplyAging command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return loans.HandleAsync(
            ReceiptHandler.ApplyAging, command.CommandId, command.Id, command.BusinessDate, "businessDate",
            loan => loan.ApplyAging(command), cancellationToken);
    }
}
