namespace Credere.Integration.Tests.Api.Workflow;

/// <summary>
/// Request bodies built from synthetic data. The applicant and the terms follow Origination's <c>ApplicationSamples</c>
/// and M2's approved IA-14 vector (InterestAccrual/reference-vectors.md); no value here is a financial reference.
/// </summary>
internal static class Samples
{
    internal static object Money(string amount, string currency = "EUR") => new { amount, currency };

    internal static object Submit(string principal = "10000.00", int termMonths = 24, string product = WorkflowApiFactory.Product) => new
    {
        applicant = new
        {
            applicantId = Guid.NewGuid().ToString("D"),
            fullName = "Test Applicant",
            dateOfBirth = "1985-06-15",
            countryCode = "DE",
            monthlyIncome = Money("4200.00"),
            monthlyDebtPayments = Money("600.00"),
        },
        product,
        requestedTerms = new { principal = Money(principal), termMonths },
    };

    internal static object Approve(string principal = "10000.00", string rate = "5", int termMonths = 24) => new
    {
        outcome = "Approve",
        rationale = "Meets the underwriting rules.",
        finalTerms = new { principal = Money(principal), nominalRatePercent = rate, termMonths },
    };
}
