using Credere.Core.ValueObjects;

namespace Credere.Modules.Documents.Application.Commands.GenerateLoanAgreement;

/// <summary>A contractual fee due at drawdown (null index) or on the identified payment row.</summary>
public sealed record ContractFee(
    string Code,
    int? PaymentIndex,
    Money Amount);
