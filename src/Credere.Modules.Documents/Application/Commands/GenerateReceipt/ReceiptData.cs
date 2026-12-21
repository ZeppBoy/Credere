using Credere.Core.ValueObjects;
using NodaTime;

namespace Credere.Modules.Documents.Application.Commands.GenerateReceipt;

/// <summary>Payment allocation, excess and resulting balances at the time of the payment.</summary>
public sealed record ReceiptData(
    LocalDate EffectiveDate,
    Money Amount,
    Money FeesAllocated,
    Money PastDueInterestAllocated,
    Money CurrentInterestAllocated,
    Money PrincipalAllocated,
    Money Excess,
    Money NewFeesOutstanding,
    Money NewPastDueInterest,
    Money NewCurrentInterest,
    Money NewRemainingPrincipal,
    string State);
