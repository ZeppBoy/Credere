using System.Globalization;
using Credere.Core.Schedules;
using Credere.Modules.Origination.Application.Commands.DecideApplication;
using Credere.Modules.Origination.Application.Queries.GetApplication;
using Credere.Modules.Origination.Contracts;
using Credere.Modules.Servicing.Application.Commands.ExecutePayoff;
using Credere.Modules.Servicing.Application.Commands.RecordPayment;
using Credere.Modules.Servicing.Application.Queries.GetLoan;
using Credere.Modules.Servicing.Application.Queries.GetLoanTimeline;
using Credere.Modules.Servicing.Application.Queries.QuotePayoff;
using Credere.Modules.Servicing.Contracts;
using NodaTime;
using NodaTime.Text;
using CoreMoney = Credere.Core.ValueObjects.Money;
using CorePercentage = Credere.Core.ValueObjects.Percentage;

namespace Credere.Api.Transport;

/// <summary>
/// Shows what a facade returned in the wire shapes of docs/api.md. It copies and formats; it computes nothing, so
/// every amount on the wire is what Servicing or Origination produced.
/// </summary>
internal static class WireMap
{
    internal static Wire.Money Money(CoreMoney money) =>
        new(money.Amount.ToString("F2", CultureInfo.InvariantCulture), money.Currency);

    internal static string Percent(CorePercentage percentage) =>
        percentage.Value.ToString("0.############################", CultureInfo.InvariantCulture);

    internal static string Date(LocalDate date) => LocalDatePattern.Iso.Format(date);

    internal static string Instant(Instant instant) => InstantPattern.General.Format(instant);

    internal static string Id(Guid id) => id.ToString("D", CultureInfo.InvariantCulture);

    internal static Wire.ApplicationSummary Summary(ApplicationView view) => new(
        Id(view.Id.Value),
        view.Applicant.FullName,
        view.Product.Value,
        Money(view.RequestedTerms.Principal),
        view.RequestedTerms.Term.Months,
        view.State,
        view.LastOutcome,
        Instant(view.SubmittedAt));

    internal static Wire.Application Application(ApplicationView view) => new(
        Id(view.Id.Value),
        view.Product.Value,
        view.State,
        new Wire.Applicant(
            Id(view.Applicant.ApplicantId),
            view.Applicant.FullName,
            Date(view.Applicant.DateOfBirth),
            view.Applicant.CountryCode,
            Money(view.Applicant.MonthlyIncome),
            Money(view.Applicant.MonthlyDebtPayments)),
        new Wire.RequestedTerms(Money(view.RequestedTerms.Principal), view.RequestedTerms.Term.Months),
        view.DecidedTerms is null ? null : Terms(view.DecidedTerms),
        view.TermsVersion,
        view.LastOutcome,
        view.LastRationale,
        Instant(view.SubmittedAt));

    internal static Wire.Decision Decision(DecisionView view) => new(
        Id(view.Id.Value),
        view.Outcome,
        view.Rationale,
        view.FinalTerms is null ? null : Terms(view.FinalTerms),
        view.TermsVersion,
        view.State);

    internal static Wire.DisbursementIntent Intent(DisbursementIntentView view) => new(
        Id(view.Id.Value),
        Id(view.SourceReference),
        view.AcceptedTermsVersion,
        view.Product,
        new Wire.DecidedTerms(Money(view.Terms.Principal), Percent(view.Terms.NominalRate), view.Terms.Term.Months),
        view.State,
        view.LoanId is { } loanId ? Id(loanId.Value) : null);

    internal static Wire.LoanSummary LoanSummary(LoanView view) => new(
        Id(view.Id.Value),
        Id(view.SourceReference),
        view.Product,
        view.State,
        Money(view.Principal),
        Money(view.RemainingPrincipal),
        Date(view.DisbursementDate),
        view.DaysPastDue);

    internal static Wire.Loan Loan(LoanView view) => new(
        Id(view.Id.Value),
        Id(view.SourceReference),
        view.TermsVersion,
        view.Product,
        view.State,
        Money(view.Principal),
        Money(view.RemainingPrincipal),
        Money(view.FeesOutstanding),
        Money(view.PastDueInterest),
        Money(view.CurrentInterest),
        Percent(view.NominalRate),
        view.DayCountConvention,
        view.Term.Months,
        view.Frequency.ToString(),
        view.Repayment,
        Date(view.DisbursementDate),
        Date(view.FirstPaymentDate),
        Date(view.AccruedThroughDate),
        view.PastDueThreshold,
        view.DefaultThreshold,
        view.DaysPastDue);

    internal static Wire.Schedule Schedule(AmortizationSchedule schedule) =>
        new(schedule.Rows.Select(row => new Wire.ScheduleRow(
            row.Index,
            Date(row.PaymentDate),
            Money(row.OpeningBalance),
            Money(row.CapitalisedInterest),
            Money(row.InterestDue),
            Money(row.PrincipalDue),
            Money(row.TotalPayment),
            Money(row.ClosingBalance))).ToArray());

    internal static Wire.TimelineEntry Timeline(LoanTimelineEntry entry) =>
        new(entry.Version, entry.EventType, Date(entry.OccurredAt), Instant(entry.RecordedAt));

    internal static Wire.Payment Payment(PaymentResult result) =>
        new(Id(result.PaymentId.Value), Allocation(result.Allocation), result.State);

    internal static Wire.PayoffResult Payoff(PayoffResult result) =>
        new(Id(result.PaymentId.Value), Allocation(result.Allocation));

    internal static Wire.PayoffQuote Quote(PayoffQuote quote) => new(
        Id(quote.Id.Value),
        Date(quote.PayoffDate),
        Money(quote.Principal),
        Money(quote.PastDueInterest),
        Money(quote.CurrentInterest),
        Money(quote.Fees),
        Money(quote.Total));

    private static Wire.DecidedTerms Terms(DecidedTerms terms) =>
        new(Money(terms.Principal), Percent(terms.NominalRate), terms.Term.Months);

    private static Wire.PaymentAllocation Allocation(PaymentAllocation allocation) => new(
        Money(allocation.FeesAllocated),
        Money(allocation.PastDueInterestAllocated),
        Money(allocation.CurrentInterestAllocated),
        Money(allocation.PrincipalAllocated),
        Money(allocation.Excess),
        Money(allocation.NewFeesOutstanding),
        Money(allocation.NewPastDueInterest),
        Money(allocation.NewCurrentInterest),
        Money(allocation.NewRemainingPrincipal));
}
