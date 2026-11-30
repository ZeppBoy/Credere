using Credere.Core.Results;
using Credere.Modules.Origination.Contracts;
using Credere.Modules.Origination.Domain;
using Credere.Modules.Origination.Infrastructure;
using NodaTime;

namespace Credere.Modules.Origination.Application.Commands.SubmitApplication;

/// <summary>
/// Handles <see cref="SubmitApplication"/>: one unit of work that writes the new application, its history, the
/// <c>ApplicationSubmitted</c> outbox event and the command receipt in one transaction (ADR-0004, ADR-0005, ADR-0007).
/// </summary>
/// <remarks>
/// One instance serves one command, over one scoped unit of work. A <see cref="ConcurrencyConflict"/> result means the
/// unit of work is stale, so the caller retries in a new scope (see <see cref="OriginationFacade"/>).
/// </remarks>
internal sealed class SubmitApplicationHandler
{
    private readonly LoanApplicationRepository _repository;
    private readonly IClock _clock;

    /// <summary>Initializes a new instance of the <see cref="SubmitApplicationHandler"/> class.</summary>
    /// <param name="repository">The unit of work.</param>
    /// <param name="clock">The clock that supplies the submission instant.</param>
    public SubmitApplicationHandler(LoanApplicationRepository repository, IClock clock)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(clock);
        _repository = repository;
        _clock = clock;
    }

    /// <summary>Submits an application, or returns the identifier a previous run of the same command produced.</summary>
    /// <param name="command">The command.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The new application id, or a <see cref="ValidationError"/>, or a <see cref="ConcurrencyConflict"/>.</returns>
    public async Task<Result<LoanApplicationId, DomainError>> HandleAsync(
        SubmitApplication command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (CommandIds.Validate(command.CommandId) is { } invalidId)
        {
            return Result<LoanApplicationId, DomainError>.Failure(invalidId);
        }

        var stored = await _repository
            .FindReceiptOutcomeAsync(ReceiptHandler.SubmitApplication, command.CommandId, cancellationToken)
            .ConfigureAwait(false);
        if (stored is not null)
        {
            return Result<LoanApplicationId, DomainError>.Success(CommandReceipts.Deserialize<LoanApplicationId>(stored));
        }

        var id = new LoanApplicationId(Guid.NewGuid());
        var submitted = LoanApplication.Submit(command, id, _clock.GetCurrentInstant());
        if (!submitted.IsSuccess)
        {
            return Result<LoanApplicationId, DomainError>.Failure(submitted.Error);
        }

        var application = submitted.Value;
        foreach (var domainEvent in application.UncommittedEvents)
        {
            _repository.Enqueue(IntegrationEventMapper.Map(domainEvent));
        }

        _repository.Add(application);
        _repository.AddReceipt(ReceiptHandler.SubmitApplication, command.CommandId, CommandReceipts.Serialize(id));

        var committed = await _repository.CommitAsync(id, cancellationToken).ConfigureAwait(false);
        return committed.IsSuccess
            ? Result<LoanApplicationId, DomainError>.Success(id)
            : Result<LoanApplicationId, DomainError>.Failure(committed.Error);
    }
}
