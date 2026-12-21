using Credere.Core.Schedules;
using Credere.Shared.Commands;

namespace Credere.Modules.Documents.Application.Commands.GenerateSchedule;

/// <summary>Requests a PDF of the original disbursement schedule.</summary>
public sealed record GenerateSchedule(
    Guid CommandId,
    Guid LoanReference,
    AmortizationSchedule Schedule,
    Guid CorrelationId) : ICommand;
