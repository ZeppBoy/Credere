using Credere.Core.Results;
using Credere.Modules.Servicing.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Credere.Modules.Servicing.Application.Commands;

/// <summary>Owns the transaction and receipt for one facade call, with a fresh context on a retry.</summary>
internal sealed class ServicingCommandRunner(IServiceScopeFactory scopeFactory)
{
    private const int MaxAttempts = 3;

    internal async Task<Result<T, DomainError>> RunAsync<T>(
        string handler,
        Guid commandId,
        string aggregate,
        Guid aggregateId,
        Func<ServicingRepository, CancellationToken, Task<Result<T, DomainError>>> apply,
        CancellationToken cancellationToken)
    {
        if (commandId == Guid.Empty)
        {
            return Result<T, DomainError>.Failure(new ValidationError("commandId", "must not be empty"));
        }

        for (var attempt = 1; ; attempt++)
        {
            var result = await AttemptAsync(handler, commandId, aggregate, aggregateId, apply, cancellationToken)
                .ConfigureAwait(false);
            if (result.IsSuccess || result.Error is not ConcurrencyConflict || attempt == MaxAttempts)
            {
                return result;
            }
        }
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
        if (outcome.IsSuccess)
        {
            repository.AddReceipt(handler, commandId, CommandOutcome.Serialize(outcome.Value));
            var commit = await repository.CommitAsync(aggregate, aggregateId, cancellationToken).ConfigureAwait(false);
            if (commit.IsSuccess)
            {
                return outcome;
            }

            outcome = Result<T, DomainError>.Failure(commit.Error);
        }

        // A concurrent winner may have committed since the first receipt check. Its state can cause a rejection
        // before this attempt reaches SaveChanges, or its receipt can cause this transaction to roll back.
        previous = await repository.FindReceiptOutcomeAsync(handler, commandId, cancellationToken).ConfigureAwait(false);
        return previous is null ? outcome : CommandOutcome.Deserialize<T>(previous);
    }
}
