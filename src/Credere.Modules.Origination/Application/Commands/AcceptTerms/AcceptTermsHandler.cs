using Credere.Core.Results;
using Credere.Modules.Origination.Contracts;
using Credere.Modules.Origination.Infrastructure;
using NodaTime;

namespace Credere.Modules.Origination.Application.Commands.AcceptTerms;

/// <summary>
/// Handles <see cref="AcceptTerms"/>: one unit of work that writes the acceptance, its history, the
/// <c>ApplicationAccepted</c> outbox event and the command receipt in one transaction (ADR-0004, ADR-0005, ADR-0007).
/// </summary>
/// <remarks>
/// One instance serves one command, over one scoped unit of work. A <see cref="ConcurrencyConflict"/> result means the
/// unit of work is stale, so the caller retries in a new scope (see <see cref="OriginationFacade"/>). The
/// <c>ApplicationAccepted</c> event is the handoff to Servicing, so it is written once per application: a second
/// command finds the application accepted and is rejected, and a repeat of the first finds its receipt.
/// </remarks>
internal sealed class AcceptTermsHandler
{
    private readonly LoanApplicationRepository _repository;
    private readonly IClock _clock;

    /// <summary>Initializes a new instance of the <see cref="AcceptTermsHandler"/> class.</summary>
    /// <param name="repository">The unit of work.</param>
    /// <param name="clock">The clock that supplies the acceptance instant.</param>
    public AcceptTermsHandler(LoanApplicationRepository repository, IClock clock)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(clock);
        _repository = repository;
        _clock = clock;
    }

    /// <summary>Records the acceptance, or returns the outcome a previous run of the same command produced.</summary>
    /// <param name="command">The command.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// Success, or <see cref="NotFound"/>, <see cref="InvalidStateTransition"/>, <see cref="StaleTermsVersion"/>, or a
    /// <see cref="ConcurrencyConflict"/>.
    /// </returns>
    public async Task<Result<Unit, DomainError>> HandleAsync(AcceptTerms command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (CommandIds.Validate(command.CommandId) is { } invalidId)
        {
            return Result<Unit, DomainError>.Failure(invalidId);
        }

        var stored = await _repository
            .FindReceiptOutcomeAsync(ReceiptHandler.AcceptTerms, command.CommandId, cancellationToken)
            .ConfigureAwait(false);
        if (stored is not null)
        {
            return Result<Unit, DomainError>.Success(Unit.Value);
        }

        var application = await _repository.FindAsync(command.Id, cancellationToken).ConfigureAwait(false);
        if (application is null)
        {
            return Result<Unit, DomainError>.Failure(new NotFound("LoanApplication", command.Id.Value));
        }

        var accepted = application.AcceptTerms(command, _clock.GetCurrentInstant());
        if (!accepted.IsSuccess)
        {
            // A duplicate that read no receipt, and then loaded the state the first run committed, is rejected by that
            // state. The receipt commits in the same transaction as the state, so it is visible now: it is the answer.
            var committedByDuplicate = await _repository
                .FindReceiptOutcomeAsync(ReceiptHandler.AcceptTerms, command.CommandId, cancellationToken)
                .ConfigureAwait(false);
            return committedByDuplicate is not null ? Result<Unit, DomainError>.Success(Unit.Value) : accepted;
        }

        foreach (var domainEvent in application.UncommittedEvents)
        {
            _repository.Enqueue(IntegrationEventMapper.Map(domainEvent));
        }

        _repository.Update(application);
        _repository.AddReceipt(ReceiptHandler.AcceptTerms, command.CommandId, CommandReceipts.EmptyOutcome);

        return await _repository.CommitAsync(command.Id, cancellationToken).ConfigureAwait(false);
    }
}
