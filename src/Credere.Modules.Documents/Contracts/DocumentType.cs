namespace Credere.Modules.Documents.Contracts;

/// <summary>The content of a generated PDF.</summary>
public enum DocumentType
{
    /// <summary>Terms and disclosure at acceptance.</summary>
    LoanAgreement,

    /// <summary>Original dated payments at disbursement.</summary>
    AmortizationSchedule,

    /// <summary>Allocation and balances at payment.</summary>
    PaymentReceipt,
}
