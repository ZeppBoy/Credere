using Credere.Modules.Servicing.Domain.Events;
using Credere.Shared.IntegrationEvents;
using Published = Credere.Modules.Servicing.IntegrationEvents;

namespace Credere.Modules.Servicing.Application.Commands;

/// <summary>Maps committed loan transitions to their publisher-owned integration contracts.</summary>
internal static class LoanIntegrationEvents
{
    internal static IIntegrationEvent? Map(LoanEvent @event)
    {
        var (loanId, date, _, correlationId) = @event.Context;
        return @event switch
        {
            LoanDisbursed disbursed => new Published.LoanDisbursed(
                Guid.NewGuid(), loanId, disbursed.SourceReference, disbursed.AcceptedTermsVersion, disbursed.Product,
                disbursed.AcceptedTerms.Principal, disbursed.AcceptedTerms.NominalRate, disbursed.ProductTerms.DayCount.Name,
                disbursed.AcceptedTerms.Term, disbursed.ProductTerms.Frequency, disbursed.ProductTerms.Repayment, date,
                disbursed.FirstPaymentDate, correlationId),
            LoanActivated => new Published.LoanActivated(Guid.NewGuid(), loanId, date, correlationId),
            PaymentReceived payment => new Published.PaymentRecorded(
                Guid.NewGuid(), loanId, payment.PaymentId, date, payment.Amount, payment.Allocation, payment.State, correlationId),
            PaymentExcessRecorded excess => new Published.PaymentExcessRecorded(
                Guid.NewGuid(), loanId, excess.PaymentId, date, excess.Excess, correlationId),
            LoanAgingEvent aged => new Published.LoanAged(
                Guid.NewGuid(), loanId, date, aged.PreviousState, aged.NewState, aged.DaysPastDue, correlationId),
            LoanPaidOff paid => new Published.LoanPaidOff(Guid.NewGuid(), loanId, paid.FinalPaymentId, date, correlationId),
            LoanWrittenOff writtenOff => new Published.LoanWrittenOff(
                Guid.NewGuid(), loanId, date, writtenOff.Reason, writtenOff.WrittenOffBalance, correlationId),
            LoanRestructured restructured => new Published.LoanRestructured(
                Guid.NewGuid(), loanId, date, restructured.Plan, correlationId),
            LoanRecovered recovered => new Published.LoanRecovered(
                Guid.NewGuid(), loanId, date, recovered.Method, recovered.RecoveredAmount, correlationId),
            InterestAccrued => null,
            _ => throw new InvalidOperationException($"Unmapped loan event type '{@event.GetType().Name}'."),
        };
    }
}
