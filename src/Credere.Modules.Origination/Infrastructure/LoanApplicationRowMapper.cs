using Credere.Core.ValueObjects;
using Credere.Modules.Origination.Application.Queries.GetApplication;
using Credere.Modules.Origination.Contracts;
using Credere.Modules.Origination.Domain;

namespace Credere.Modules.Origination.Infrastructure;

/// <summary>Copies an aggregate onto its current-state row, and a row onto the public <see cref="ApplicationView"/>.</summary>
internal static class LoanApplicationRowMapper
{
    /// <summary>Writes the aggregate's state onto <paramref name="row"/>, including its stream version.</summary>
    /// <param name="row">The row to fill. A tracked row keeps its concurrency token.</param>
    /// <param name="application">The aggregate.</param>
    internal static void Apply(LoanApplicationRow row, LoanApplication application)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(application);

        var applicant = application.Applicant;
        row.Id = application.Id;
        row.ApplicantId = applicant.ApplicantId;
        row.FullName = applicant.FullName;
        row.DateOfBirth = applicant.DateOfBirth;
        row.CountryCode = applicant.CountryCode;
        row.MonthlyIncomeAmount = applicant.MonthlyIncome.Amount;
        row.MonthlyIncomeCurrency = applicant.MonthlyIncome.Currency;
        row.MonthlyDebtPaymentsAmount = applicant.MonthlyDebtPayments.Amount;
        row.MonthlyDebtPaymentsCurrency = applicant.MonthlyDebtPayments.Currency;
        row.ProductCode = application.Product.Value;
        row.RequestedPrincipalAmount = application.Terms.Principal.Amount;
        row.RequestedPrincipalCurrency = application.Terms.Principal.Currency;
        row.RequestedTermMonths = application.Terms.Term.Months;
        row.SubmittedAt = application.SubmittedAt;
        row.State = application.State;
        row.TermsVersion = application.TermsVersion;

        var decided = application.DecidedTerms;
        row.DecidedPrincipalAmount = decided?.Principal.Amount;
        row.DecidedPrincipalCurrency = decided?.Principal.Currency;
        row.DecidedNominalRate = decided?.NominalRate.Value;
        row.DecidedTermMonths = decided?.Term.Months;

        var decision = application.Decision;
        row.LastOutcome = decision?.Outcome;
        row.LastRationale = decision?.Rationale;
        row.LastDecidedAt = decision?.DecidedAt;
        row.StreamVersion = application.Version;
    }

    /// <summary>Builds the public view of a row.</summary>
    /// <param name="row">The row.</param>
    /// <returns>The view.</returns>
    /// <exception cref="InvalidOperationException">The row holds a value the domain would not have stored.</exception>
    internal static ApplicationView ToView(LoanApplicationRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return new ApplicationView(
            row.Id,
            ToApplicant(row),
            ProductCode.Create(row.ProductCode).Value,
            ToRequestedTerms(row),
            ToDecidedTerms(row),
            row.TermsVersion,
            row.State,
            row.LastOutcome,
            row.LastRationale,
            row.SubmittedAt);
    }

    /// <summary>
    /// Builds the snapshot the aggregate is restored from for a command (ADR-0004). The row's stream version is the
    /// snapshot's version, so the next event the aggregate raises follows the last one stored.
    /// </summary>
    /// <param name="row">The current-state row.</param>
    /// <returns>The snapshot.</returns>
    /// <exception cref="InvalidOperationException">The row holds a value the domain would not have stored.</exception>
    internal static LoanApplicationSnapshot ToSnapshot(LoanApplicationRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        UnderwritingDecision? decision = null;
        if (row.LastOutcome is { } outcome)
        {
            decision = new UnderwritingDecision(
                outcome,
                row.LastRationale ?? throw new InvalidOperationException(
                    $"Application {row.Id.Value} has a decision outcome but no rationale."),
                row.LastDecidedAt ?? throw new InvalidOperationException(
                    $"Application {row.Id.Value} has a decision outcome but no decision time."));
        }

        return new LoanApplicationSnapshot(
            row.Id,
            ToApplicant(row),
            ProductCode.Create(row.ProductCode).Value,
            ToRequestedTerms(row),
            row.SubmittedAt,
            row.State,
            decision,
            ToDecidedTerms(row),
            row.TermsVersion,
            row.StreamVersion);
    }

    private static ApplicantSnapshot ToApplicant(LoanApplicationRow row) =>
        new(
            row.ApplicantId,
            row.FullName,
            row.DateOfBirth,
            row.CountryCode,
            ToMoney(row.MonthlyIncomeAmount, row.MonthlyIncomeCurrency),
            ToMoney(row.MonthlyDebtPaymentsAmount, row.MonthlyDebtPaymentsCurrency));

    private static RequestedTerms ToRequestedTerms(LoanApplicationRow row) =>
        new(
            ToMoney(row.RequestedPrincipalAmount, row.RequestedPrincipalCurrency),
            LoanTerm.Create(row.RequestedTermMonths).Value);

    private static DecidedTerms? ToDecidedTerms(LoanApplicationRow row)
    {
        if (row.DecidedPrincipalAmount is { } principal
            && row.DecidedPrincipalCurrency is { } currency
            && row.DecidedNominalRate is { } rate
            && row.DecidedTermMonths is { } months)
        {
            return new DecidedTerms(
                ToMoney(principal, currency),
                Percentage.Create(rate).Value,
                LoanTerm.Create(months).Value);
        }

        return null;
    }

    private static Money ToMoney(decimal amount, string currency) => Money.Create(amount, currency).Value;
}
