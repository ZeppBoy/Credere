using Credere.Shared.Commands;

namespace Credere.Modules.Documents.Application.Commands.GenerateLoanAgreement;

/// <summary>Requests the agreement for a disbursement using the event id as the command id.</summary>
public sealed record GenerateLoanAgreement(
    Guid CommandId,
    Guid LoanReference,
    LoanAgreementData Data,
    Guid CorrelationId) : ICommand;
