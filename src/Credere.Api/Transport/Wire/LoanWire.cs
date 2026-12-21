using System.Text.Json.Serialization;
using Credere.Modules.Servicing.Contracts;

namespace Credere.Api.Transport.Wire;

// The wire shapes of the disbursement-intent and loan endpoints (docs/api.md, Disbursement intents and loans).

/// <summary>An accepted application waiting for, or already past, the treasury confirmation.</summary>
/// <param name="Id">The intent id.</param>
/// <param name="SourceReference">The application id the intent came from.</param>
/// <param name="AcceptedTermsVersion">The version of the terms the borrower accepted.</param>
/// <param name="Product">The product code.</param>
/// <param name="Terms">The accepted terms.</param>
/// <param name="State">Pending or Disbursed.</param>
/// <param name="LoanId">The loan the disbursement created, or <see langword="null"/> while pending.</param>
[JsonNumberHandling(JsonNumberHandling.Strict)]
public sealed record DisbursementIntent(
    string Id,
    string SourceReference,
    int AcceptedTermsVersion,
    string Product,
    DecidedTerms Terms,
    [property: JsonConverter(typeof(JsonStringEnumConverter<DisbursementIntentState>))] DisbursementIntentState State,
    string? LoanId);

/// <summary>The body of <c>POST /disbursement-intents/{id}/disbursement</c>.</summary>
/// <param name="DisbursementDate">The business date of the disbursement, <c>yyyy-MM-dd</c>.</param>
/// <param name="FirstPaymentDate">The date of the first scheduled payment, <c>yyyy-MM-dd</c>.</param>
public sealed record DisburseRequest(string DisbursementDate, string FirstPaymentDate);

/// <summary>The response of a disbursement.</summary>
/// <param name="LoanId">The new loan id.</param>
public sealed record LoanCreated(string LoanId);

/// <summary>A loan in a list.</summary>
/// <param name="Id">The loan id.</param>
/// <param name="SourceReference">The application id the loan came from.</param>
/// <param name="Product">The product code.</param>
/// <param name="State">The loan state.</param>
/// <param name="Principal">The disbursed principal.</param>
/// <param name="RemainingPrincipal">The principal still owed.</param>
/// <param name="DisbursementDate">The disbursement date.</param>
/// <param name="DaysPastDue">The days past due, or <see langword="null"/> when none are recorded.</param>
[JsonNumberHandling(JsonNumberHandling.Strict)]
public sealed record LoanSummary(
    string Id,
    string SourceReference,
    string Product,
    [property: JsonConverter(typeof(JsonStringEnumConverter<LoanState>))] LoanState State,
    Money Principal,
    Money RemainingPrincipal,
    string DisbursementDate,
    int? DaysPastDue);

/// <summary>One loan with its balances, terms and thresholds, as Servicing computed them.</summary>
/// <param name="Id">The loan id.</param>
/// <param name="SourceReference">The application id the loan came from.</param>
/// <param name="TermsVersion">The version of the accepted terms.</param>
/// <param name="Product">The product code.</param>
/// <param name="State">The loan state.</param>
/// <param name="Principal">The disbursed principal.</param>
/// <param name="RemainingPrincipal">The principal still owed.</param>
/// <param name="FeesOutstanding">The fees still owed.</param>
/// <param name="PastDueInterest">The past-due interest still owed.</param>
/// <param name="CurrentInterest">The accrued current interest still owed.</param>
/// <param name="NominalRatePercent">The nominal annual rate in percent units.</param>
/// <param name="DayCountConvention">The day-count convention name.</param>
/// <param name="TermMonths">The term in months.</param>
/// <param name="Frequency">The payment frequency name.</param>
/// <param name="Repayment">The repayment type.</param>
/// <param name="DisbursementDate">The disbursement date.</param>
/// <param name="FirstPaymentDate">The first payment date.</param>
/// <param name="AccruedThroughDate">The date interest is accrued through.</param>
/// <param name="PastDueThreshold">The days past due that make a loan past due.</param>
/// <param name="DefaultThreshold">The days past due that make a loan defaulted.</param>
/// <param name="DaysPastDue">The days past due, or <see langword="null"/> when none are recorded.</param>
[JsonNumberHandling(JsonNumberHandling.Strict)]
public sealed record Loan(
    string Id,
    string SourceReference,
    int TermsVersion,
    string Product,
    [property: JsonConverter(typeof(JsonStringEnumConverter<LoanState>))] LoanState State,
    Money Principal,
    Money RemainingPrincipal,
    Money FeesOutstanding,
    Money PastDueInterest,
    Money CurrentInterest,
    string NominalRatePercent,
    string DayCountConvention,
    int TermMonths,
    string Frequency,
    [property: JsonConverter(typeof(JsonStringEnumConverter<RepaymentType>))] RepaymentType Repayment,
    string DisbursementDate,
    string FirstPaymentDate,
    string AccruedThroughDate,
    int PastDueThreshold,
    int DefaultThreshold,
    int? DaysPastDue);

/// <summary>The loan's original amortization schedule.</summary>
/// <param name="Rows">The dated rows.</param>
public sealed record Schedule(IReadOnlyList<ScheduleRow> Rows);

/// <summary>One dated row of a schedule.</summary>
/// <param name="Index">The row number, from 1.</param>
/// <param name="PaymentDate">The payment date.</param>
/// <param name="OpeningBalance">The balance before the payment.</param>
/// <param name="CapitalisedInterest">The interest added to the balance.</param>
/// <param name="InterestDue">The interest due.</param>
/// <param name="PrincipalDue">The principal due.</param>
/// <param name="TotalPayment">The total payment.</param>
/// <param name="ClosingBalance">The balance after the payment.</param>
public sealed record ScheduleRow(
    int Index,
    string PaymentDate,
    Money OpeningBalance,
    Money CapitalisedInterest,
    Money InterestDue,
    Money PrincipalDue,
    Money TotalPayment,
    Money ClosingBalance);

/// <summary>One entry of a loan's history, without its payload.</summary>
/// <param name="Version">The loan's history stream version.</param>
/// <param name="EventType">The history event name, such as <c>LoanActivated</c>.</param>
/// <param name="OccurredAt">The business date.</param>
/// <param name="RecordedAt">The instant it was recorded, in ISO 8601 UTC.</param>
[JsonNumberHandling(JsonNumberHandling.Strict)]
public sealed record TimelineEntry(long Version, string EventType, string OccurredAt, string RecordedAt);

/// <summary>The body of <c>POST /loans/{id}/activation</c>.</summary>
/// <param name="EffectiveDate">The business date of the activation, <c>yyyy-MM-dd</c>.</param>
public sealed record ActivateRequest(string EffectiveDate);

/// <summary>The body of <c>POST /loans/{id}/payments</c>.</summary>
/// <param name="Amount">The amount paid.</param>
/// <param name="EffectiveDate">The business date of the payment, <c>yyyy-MM-dd</c>.</param>
public sealed record RecordPaymentRequest(Money Amount, string EffectiveDate);

/// <summary>How a payment was split across the balances, as Servicing allocated it.</summary>
/// <param name="FeesAllocated">The part paid to fees.</param>
/// <param name="PastDueInterestAllocated">The part paid to past-due interest.</param>
/// <param name="CurrentInterestAllocated">The part paid to current interest.</param>
/// <param name="PrincipalAllocated">The part paid to principal.</param>
/// <param name="Excess">The overpayment, positive only when the loan is fully paid.</param>
/// <param name="NewFeesOutstanding">The fees owed afterwards.</param>
/// <param name="NewPastDueInterest">The past-due interest owed afterwards.</param>
/// <param name="NewCurrentInterest">The current interest owed afterwards.</param>
/// <param name="NewRemainingPrincipal">The principal owed afterwards.</param>
public sealed record PaymentAllocation(
    Money FeesAllocated,
    Money PastDueInterestAllocated,
    Money CurrentInterestAllocated,
    Money PrincipalAllocated,
    Money Excess,
    Money NewFeesOutstanding,
    Money NewPastDueInterest,
    Money NewCurrentInterest,
    Money NewRemainingPrincipal);

/// <summary>The result of recording a payment.</summary>
/// <param name="PaymentId">The payment id.</param>
/// <param name="Allocation">The allocation.</param>
/// <param name="State">The loan state after the payment.</param>
public sealed record Payment(
    string PaymentId,
    PaymentAllocation Allocation,
    [property: JsonConverter(typeof(JsonStringEnumConverter<LoanState>))] LoanState State);

/// <summary>What it costs to pay the loan off on a date.</summary>
/// <param name="LoanId">The loan id.</param>
/// <param name="PayoffDate">The payoff date.</param>
/// <param name="Principal">The principal.</param>
/// <param name="PastDueInterest">The past-due interest.</param>
/// <param name="CurrentInterest">The current interest.</param>
/// <param name="Fees">The fees.</param>
/// <param name="Total">The total, which the payoff request must quote back.</param>
public sealed record PayoffQuote(
    string LoanId,
    string PayoffDate,
    Money Principal,
    Money PastDueInterest,
    Money CurrentInterest,
    Money Fees,
    Money Total);

/// <summary>The body of <c>POST /loans/{id}/payoff</c>.</summary>
/// <param name="PayoffDate">The payoff date, <c>yyyy-MM-dd</c>.</param>
/// <param name="QuotedTotal">The total the operator was quoted. A different current total is a 422.</param>
public sealed record ExecutePayoffRequest(string PayoffDate, Money QuotedTotal);

/// <summary>The result of a payoff.</summary>
/// <param name="PaymentId">The payment id.</param>
/// <param name="Allocation">The allocation.</param>
public sealed record PayoffResult(string PaymentId, PaymentAllocation Allocation);
