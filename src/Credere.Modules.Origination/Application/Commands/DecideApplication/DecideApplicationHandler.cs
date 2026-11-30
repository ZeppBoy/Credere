using Credere.Core.Results;
using Credere.Modules.Origination.Infrastructure;
using NodaTime;

namespace Credere.Modules.Origination.Application.Commands.DecideApplication;

/// <summary>
/// Handles <see cref="DecideApplication"/>: one unit of work that writes the decision, its history, the
/// <c>ApplicationDecided</c> outbox event and the command receipt in one transaction (ADR-0004, ADR-0005, ADR-0007).
/// </summary>
/// <remarks>
/// One instance serves one command, over one scoped unit of work. A <see cref="ConcurrencyConflict"/> result means the
/// unit of work is stale, so the caller retries in a new scope (see <see cref="OriginationFacade"/>).
/// </remarks>
internal sealed class DecideApplicationHandler
{
    private readonly LoanApplicationRepository _repository;
    private readonly IClock _clock;

    /// <summary>Initializes a new instance of the <see cref="DecideApplicationHandler"/> class.</summary>
    /// <param name="repository">The unit of work.</param>
    /// <param name="clock">The clock that supplies the decision instant.</param>
    public DecideApplicationHandler(LoanApplicationRepository repository, IClock clock)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(clock);
        _repository = repository;
        _clock = clock;
    }

    /// <summary>Records a decision, or returns the outcome a previous run of the same command produced.</summary>
    /// <param name="command">The command.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// The recorded decision, or <see cref="NotFound"/>, <see cref="InvalidStateTransition"/>, a
    /// <see cref="ValidationError"/>, or a <see cref="ConcurrencyConflict"/>.
    /// </returns>
    public async Task<Result<DecisionView, DomainError>> HandleAsync(
        DecideApplication command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (CommandIds.Validate(command.CommandId) is { } invalidId)
        {
            return Result<DecisionView, DomainError>.Failure(invalidId);
        }

        var stored = await _repository
            .FindReceiptOutcomeAsync(ReceiptHandler.DecideApplication, command.CommandId, cancellationToken)
            .ConfigureAwait(false);
        if (stored is not null)
        {
            return Result<DecisionView, DomainError>.Success(CommandReceipts.Deserialize<DecisionView>(stored));
        }

        var application = await _repository.FindAsync(command.Id, cancellationToken).ConfigureAwait(false);
        if (application is null)
        {
            return Result<DecisionView, DomainError>.Failure(new NotFound("LoanApplication", command.Id.Value));
        }

        var decided = application.Decide(command, _clock.GetCurrentInstant());
        if (!decided.IsSuccess)
        {
            // A duplicate that read no receipt, and then loaded the state the first run committed, is rejected by that
            // state. The receipt commits in the same transaction as the state, so it is visible now: it is the answer.
            var committedByDuplicate = await _repository
                .FindReceiptOutcomeAsync(ReceiptHandler.DecideApplication, command.CommandId, cancellationToken)
                .ConfigureAwait(false);
            return committedByDuplicate is not null
                ? Result<DecisionView, DomainError>.Success(CommandReceipts.Deserialize<DecisionView>(committedByDuplicate))
                : Result<DecisionView, DomainError>.Failure(decided.Error);
        }

        // A successful decision always records one, so the decision and, for an approval, the terms are set.
        var decision = application.Decision!;
        var view = new DecisionView(
            application.Id,
            decision.Outcome,
            decision.Rationale,
            application.DecidedTerms,
            application.TermsVersion,
            application.State);

        foreach (var domainEvent in application.UncommittedEvents)
        {
            _repository.Enqueue(IntegrationEventMapper.Map(domainEvent));
        }

        _repository.Update(application);
        _repository.AddReceipt(ReceiptHandler.DecideApplication, command.CommandId, CommandReceipts.Serialize(view));

        var committed = await _repository.CommitAsync(command.Id, cancellationToken).ConfigureAwait(false);
        return committed.IsSuccess
            ? Result<DecisionView, DomainError>.Success(view)
            : Result<DecisionView, DomainError>.Failure(committed.Error);
    }
}
