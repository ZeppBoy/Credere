using Credere.Core.Schedules;
using Credere.Core.ValueObjects;
using NodaTime;

namespace Credere.Modules.Origination.Contracts;

/// <summary>The figures and assumptions frozen at acceptance. DisclosedAprc is in percent units.</summary>
public sealed record AcceptedDisclosure(
    Percentage DisclosedAprc,
    Money TotalPayable,
    IReadOnlyList<ContractFee> Fees,
    LocalDate AssumedDisbursementDate,
    LocalDate AssumedFirstPaymentDate,
    string DayCountConvention,
    PaymentFrequency Frequency,
    string Repayment)
{
    /// <summary>Gets a copy of the contractual fees, including repeated charges.</summary>
    public IReadOnlyList<ContractFee> Fees
    {
        get;
        init => field = Array.AsReadOnly(value.ToArray());
    } = Array.AsReadOnly(Fees.ToArray());

    /// <summary>Compares the complete acceptance snapshot, including its original fee sequence.</summary>
    public bool Equals(AcceptedDisclosure? other) =>
        ReferenceEquals(this, other) ||
        (other is not null && DisclosedAprc == other.DisclosedAprc && TotalPayable == other.TotalPayable &&
            AssumedDisbursementDate == other.AssumedDisbursementDate &&
            AssumedFirstPaymentDate == other.AssumedFirstPaymentDate &&
            DayCountConvention == other.DayCountConvention && Frequency == other.Frequency &&
            Repayment == other.Repayment && Fees.SequenceEqual(other.Fees));

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(DisclosedAprc);
        hash.Add(TotalPayable);
        hash.Add(AssumedDisbursementDate);
        hash.Add(AssumedFirstPaymentDate);
        hash.Add(DayCountConvention);
        hash.Add(Frequency);
        hash.Add(Repayment);
        foreach (var fee in Fees)
        {
            hash.Add(fee);
        }

        return hash.ToHashCode();
    }
}
