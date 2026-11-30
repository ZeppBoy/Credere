using Credere.Core.Results;
using Credere.Modules.Servicing.Infrastructure;

namespace Credere.Modules.Servicing.Application.Commands.Activate;

internal sealed class ActivateHandler(LoanCommandHandler loans, ServicingOptions options)
{
    internal Task<Result<Unit, DomainError>> HandleAsync(Activate command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return loans.HandleAsync(
            ReceiptHandler.Activate, command.CommandId, command.Id, command.EffectiveDate, "effectiveDate",
            loan => loan.Activate(command, options.GetCalendar(loan.ProductTerms.Calendar)), cancellationToken);
    }
}
