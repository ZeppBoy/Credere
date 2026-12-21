using NodaTime;

namespace Credere.Modules.Origination.Contracts;

/// <summary>Private host projection for one accepted application version. Exclude party details from events.</summary>
public sealed record AcceptedAgreementSnapshot(
    LoanApplicationId ApplicationId,
    int TermsVersion,
    Instant AcceptedAt,
    ProductCode Product,
    DecidedTerms AcceptedTerms,
    AcceptedDisclosure Disclosure,
    string BorrowerName,
    string CreditorName,
    string Jurisdiction,
    string TemplateVersion);
