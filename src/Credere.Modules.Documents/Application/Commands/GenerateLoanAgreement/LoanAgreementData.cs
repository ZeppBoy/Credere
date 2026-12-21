using NodaTime;

namespace Credere.Modules.Documents.Application.Commands.GenerateLoanAgreement;

/// <summary>Compares the two producers’ terms while retaining the original acceptance disclosure.</summary>
public sealed record LoanAgreementData(
    Guid SourceReference,
    int AcceptedTermsVersion,
    Instant AcceptedAt,
    string Product,
    AgreementTerms AcceptedTerms,
    AgreementTerms DisbursedTerms,
    AgreementDisclosure Disclosure);
