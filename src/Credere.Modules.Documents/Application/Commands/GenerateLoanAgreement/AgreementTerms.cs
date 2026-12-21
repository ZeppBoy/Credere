using Credere.Core.ValueObjects;

namespace Credere.Modules.Documents.Application.Commands.GenerateLoanAgreement;

/// <summary>The terms supplied independently by each producer for comparison.</summary>
public sealed record AgreementTerms(
    Money Principal,
    Percentage NominalRate,
    LoanTerm Term,
    IReadOnlyList<ContractFee> Fees)
{
    /// <summary>Gets a copy of the contractual fees, including repeated charges.</summary>
    public IReadOnlyList<ContractFee> Fees
    {
        get;
        init => field = Array.AsReadOnly(value.ToArray());
    } = Array.AsReadOnly(Fees.ToArray());
}
