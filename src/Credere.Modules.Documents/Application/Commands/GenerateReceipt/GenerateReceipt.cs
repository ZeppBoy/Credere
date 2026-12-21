using Credere.Shared.Commands;

namespace Credere.Modules.Documents.Application.Commands.GenerateReceipt;

/// <summary>Requests a receipt for one recorded payment using the event id as the command id.</summary>
public sealed record GenerateReceipt(
    Guid CommandId,
    Guid LoanReference,
    Guid PaymentReference,
    ReceiptData Data,
    Guid CorrelationId) : ICommand;
