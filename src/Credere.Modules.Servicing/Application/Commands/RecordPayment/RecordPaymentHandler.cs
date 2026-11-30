using Credere.Core.Rates;
using Credere.Core.Results;
using Credere.Modules.Servicing.Contracts;
using Credere.Modules.Servicing.Infrastructure;

namespace Credere.Modules.Servicing.Application.Commands.RecordPayment;

internal sealed class RecordPaymentHandler(LoanCommandHandler loans, IInterestCalculator calculator)
{
    internal Task<Result<PaymentResult, DomainError>> HandleAsync(RecordPayment command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return loans.HandleAsync(
            ReceiptHandler.RecordPayment, command.CommandId, command.Id, command.EffectiveDate, "effectiveDate",
            loan => loan.RecordPayment(command, new PaymentId(Guid.NewGuid()), calculator), cancellationToken);
    }
}
