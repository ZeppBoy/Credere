using System.Text.Json.Serialization;
using Credere.Modules.Origination.Contracts;

namespace Credere.Api.Transport.Wire;

// The wire shapes of the application endpoints (docs/api.md, Applications). They are one family, so they share a file.

/// <summary>The applicant as submitted and as shown on an application.</summary>
/// <param name="ApplicantId">The applicant's GUID.</param>
/// <param name="FullName">The applicant's full name.</param>
/// <param name="DateOfBirth">The date of birth, <c>yyyy-MM-dd</c>.</param>
/// <param name="CountryCode">The two-letter country code.</param>
/// <param name="MonthlyIncome">The monthly income.</param>
/// <param name="MonthlyDebtPayments">The monthly debt payments.</param>
[JsonNumberHandling(JsonNumberHandling.Strict)]
public sealed record Applicant(
    string ApplicantId,
    string FullName,
    string DateOfBirth,
    string CountryCode,
    Money MonthlyIncome,
    Money MonthlyDebtPayments);

/// <summary>The terms the applicant asked for.</summary>
/// <param name="Principal">The requested principal.</param>
/// <param name="TermMonths">The requested term in whole months.</param>
[JsonNumberHandling(JsonNumberHandling.Strict)]
public sealed record RequestedTerms(Money Principal, int TermMonths);

/// <summary>The terms an underwriting decision approves.</summary>
/// <param name="Principal">The approved principal.</param>
/// <param name="NominalRatePercent">The nominal annual rate in percent units, such as <c>"5"</c> for 5%.</param>
/// <param name="TermMonths">The approved term in whole months.</param>
[JsonNumberHandling(JsonNumberHandling.Strict)]
public sealed record DecidedTerms(Money Principal, string NominalRatePercent, int TermMonths);

/// <summary>An application in a list. It is the only application shape that carries a personal field, the applicant's name.</summary>
/// <param name="Id">The application id.</param>
/// <param name="ApplicantName">The applicant's name.</param>
/// <param name="Product">The product code.</param>
/// <param name="RequestedPrincipal">The requested principal.</param>
/// <param name="RequestedTermMonths">The requested term in months.</param>
/// <param name="State">The application state.</param>
/// <param name="LastOutcome">The latest underwriting outcome, or <see langword="null"/> before any.</param>
/// <param name="SubmittedAt">When the application was submitted, an ISO 8601 UTC instant.</param>
[JsonNumberHandling(JsonNumberHandling.Strict)]
public sealed record ApplicationSummary(
    string Id,
    string ApplicantName,
    string Product,
    Money RequestedPrincipal,
    int RequestedTermMonths,
    [property: JsonConverter(typeof(JsonStringEnumConverter<LoanApplicationState>))] LoanApplicationState State,
    [property: JsonConverter(typeof(JsonStringEnumConverter<DecisionOutcome>))] DecisionOutcome? LastOutcome,
    string SubmittedAt);

/// <summary>One application with its applicant and terms.</summary>
/// <param name="Id">The application id.</param>
/// <param name="Product">The product code.</param>
/// <param name="State">The application state.</param>
/// <param name="Applicant">The applicant.</param>
/// <param name="RequestedTerms">The requested terms.</param>
/// <param name="DecidedTerms">The approved terms, or <see langword="null"/> when none are approved.</param>
/// <param name="TermsVersion">The version of the approved terms, which acceptance must name.</param>
/// <param name="LastOutcome">The latest underwriting outcome, or <see langword="null"/> before any.</param>
/// <param name="LastRationale">The operator's rationale for that outcome, or <see langword="null"/>.</param>
/// <param name="SubmittedAt">When the application was submitted, an ISO 8601 UTC instant.</param>
[JsonNumberHandling(JsonNumberHandling.Strict)]
public sealed record Application(
    string Id,
    string Product,
    [property: JsonConverter(typeof(JsonStringEnumConverter<LoanApplicationState>))] LoanApplicationState State,
    Applicant Applicant,
    RequestedTerms RequestedTerms,
    DecidedTerms? DecidedTerms,
    int TermsVersion,
    [property: JsonConverter(typeof(JsonStringEnumConverter<DecisionOutcome>))] DecisionOutcome? LastOutcome,
    string? LastRationale,
    string SubmittedAt);

/// <summary>The body of <c>POST /applications</c>.</summary>
/// <param name="Applicant">The applicant.</param>
/// <param name="Product">The product code: 1 to 32 characters of A-Z, 0-9, <c>-</c> and <c>_</c>.</param>
/// <param name="RequestedTerms">The requested terms.</param>
public sealed record SubmitApplicationRequest(Applicant Applicant, string Product, RequestedTerms RequestedTerms);

/// <summary>The response of <c>POST /applications</c>.</summary>
/// <param name="Id">The new application id.</param>
public sealed record ApplicationCreated(string Id);

/// <summary>The body of <c>POST /applications/{id}/decision</c>.</summary>
/// <param name="Outcome">One of <c>Approve</c>, <c>Decline</c> and <c>HumanReview</c>.</param>
/// <param name="Rationale">The operator's rationale. It must not hold personal data beyond what the application shows.</param>
/// <param name="FinalTerms">The approved terms: required for <c>Approve</c> and absent otherwise.</param>
public sealed record DecideApplicationRequest(string Outcome, string Rationale, DecidedTerms? FinalTerms = null);

/// <summary>The recorded underwriting decision.</summary>
/// <param name="Id">The application id.</param>
/// <param name="Outcome">The recorded outcome.</param>
/// <param name="Rationale">The recorded rationale.</param>
/// <param name="FinalTerms">The approved terms, or <see langword="null"/>.</param>
/// <param name="TermsVersion">The version of the terms after the decision.</param>
/// <param name="State">The application state after the decision.</param>
[JsonNumberHandling(JsonNumberHandling.Strict)]
public sealed record Decision(
    string Id,
    [property: JsonConverter(typeof(JsonStringEnumConverter<DecisionOutcome>))] DecisionOutcome Outcome,
    string Rationale,
    DecidedTerms? FinalTerms,
    int TermsVersion,
    [property: JsonConverter(typeof(JsonStringEnumConverter<LoanApplicationState>))] LoanApplicationState State);
