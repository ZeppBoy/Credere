using Credere.Core.Schedules;
using Credere.Core.ValueObjects;
using NodaTime;

namespace Credere.Modules.Documents.Application.Commands.GenerateLoanAgreement;

/// <summary>Accepted figures, assumptions and template selection, preserved without recalculation.</summary>
public sealed record AgreementDisclosure(
    string BorrowerName,
    string CreditorName,
    Percentage DisclosedAprc,
    Money TotalPayable,
    LocalDate AssumedDisbursementDate,
    LocalDate AssumedFirstPaymentDate,
    string DayCountConvention,
    PaymentFrequency Frequency,
    string Repayment,
    string Jurisdiction,
    string TemplateVersion);
