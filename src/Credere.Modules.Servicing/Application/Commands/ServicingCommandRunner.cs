using Credere.Core.Results;
using Credere.Modules.Servicing.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Credere.Modules.Servicing.Application.Commands;

/// <summary>Owns the transaction and receipt for one facade call, with a fresh context on a retry.</summary>
internal sealed class ServicingCommandRunner(IServiceScopeFactory scopeFactory)
{
    internal async Task<Result<T, DomainError>> RunAsync<T>(
        string handler,
        Guid commandId,
        string aggregate,
        Guid aggregateId,
        Func<ServicingRepository, CancellationToken, Task<Result<T, DomainError>>> apply,
        CancellationToken cancellationToken,
        bool reconcileConflict = false)
    {
        if (commandId == Guid.Empty)
        {
            return Result<T, DomainError>.Failure(new ValidationError("commandId", "must not be empty"));
        }

        var result = await AttemptAsync(handler, commandId, aggregate, aggregateId, apply, cancellationToken)
            .ConfigureAwait(false);
        return reconcileConflict && !result.IsSuccess && result.Error is ConcurrencyConflict
            ? await AttemptAsync(handler, commandId, aggregate, aggregateId, apply, cancellationToken).ConfigureAwait(false)
            : result;
    }

    private async Task<Result<T, DomainError>> AttemptAsync<T>(
        string handler,
        Guid commandId,
        string aggregate,
        Guid aggregateId,
        Func<ServicingRepository, CancellationToken, Task<Result<T, DomainError>>> apply,
        CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<ServicingRepository>();
        var previous = await repository.FindReceiptOutcomeAsync(handler, commandId, cancellationToken).ConfigureAwait(false);
        if (previous is not null)
        {
            return CommandOutcome.Deserialize<T>(previous);
        }

        var outcome = await apply(repository, cancellationToken).ConfigureAwait(false);
        repository.AddReceipt(handler, commandId, CommandOutcome.Serialize(outcome));
        var commit = await repository.CommitAsync(aggregate, aggregateId, cancellationToken).ConfigureAwait(false);
        if (commit.IsSuccess)
        {
            return outcome;
        }

        // The losing transaction is rolled back. A concurrent delivery of this command may already have its receipt.
        previous = await repository.FindReceiptOutcomeAsync(handler, commandId, cancellationToken).ConfigureAwait(false);
        return previous is null
            ? Result<T, DomainError>.Failure(commit.Error)
            : CommandOutcome.Deserialize<T>(previous);
    }
}
