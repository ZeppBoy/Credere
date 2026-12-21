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
}
