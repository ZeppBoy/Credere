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

    /// <summary>Matches contractual charges regardless of producer order, retaining duplicates.</summary>
    public bool Equals(AgreementTerms? other) =>
        ReferenceEquals(this, other) ||
        (other is not null && Principal == other.Principal && NominalRate == other.NominalRate &&
            Term == other.Term && Fees.Count == other.Fees.Count &&
            OrderedFees().SequenceEqual(other.OrderedFees()));

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Principal);
        hash.Add(NominalRate);
        hash.Add(Term);
        foreach (var fee in OrderedFees())
        {
            hash.Add(fee);
        }

        return hash.ToHashCode();
    }

    // Preserve the original sequence for rendering. Only comparison needs a common order.
    private IOrderedEnumerable<ContractFee> OrderedFees() => Fees
        .OrderBy(fee => fee.Code, StringComparer.Ordinal)
        .ThenBy(fee => fee.PaymentIndex)
        .ThenBy(fee => fee.Amount.Currency, StringComparer.Ordinal)
        .ThenBy(fee => fee.Amount.Amount);
}
