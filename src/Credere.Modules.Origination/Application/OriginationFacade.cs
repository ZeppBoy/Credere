using Credere.Core.Results;
using Credere.Modules.Origination.Application.Commands.AcceptTerms;
using Credere.Modules.Origination.Application.Commands.DecideApplication;
using Credere.Modules.Origination.Application.Commands.SubmitApplication;
using Credere.Modules.Origination.Application.Commands.WithdrawApplication;
using Credere.Modules.Origination.Application.Queries.GetApplication;
using Credere.Modules.Origination.Application.Queries.ListApplications;
using Credere.Modules.Origination.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Credere.Modules.Origination.Application;

/// <summary>
/// The implementation of <see cref="IOriginationModule"/>: every call runs in a scope of its own, so it has its own
/// unit of work.
/// </summary>
/// <remarks>
/// <para>
/// A command that loses a race with another writer, or with a duplicate of itself, returns
/// <see cref="ConcurrencyConflict"/> from its unit of work, which then holds stale rows (ADR-0004, ADR-0007). The
/// facade runs it again in a new scope, up to <see cref="MaxAttempts"/> times. A repeated command then finds its
/// receipt and returns the stored outcome, and a different command evaluates the new state, so a caller sees
/// <see cref="ConcurrencyConflict"/> only when the aggregate stays contended.
/// </para>
/// <para>The facade holds no state, so one instance serves the whole host.</para>
/// </remarks>
internal sealed class OriginationFacade : IOriginationModule
{
    /// <summary>The number of times a command runs before a conflict is returned to the caller.</summary>
    internal const int MaxAttempts = 3;

    private readonly IServiceScopeFactory _scopes;

    /// <summary>Initializes a new instance of the <see cref="OriginationFacade"/> class.</summary>
    /// <param name="scopes">The factory of the scopes that give each call its own unit of work.</param>
    public OriginationFacade(IServiceScopeFactory scopes)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        _scopes = scopes;
    }

    /// <inheritdoc />
    public Task<Result<LoanApplicationId, DomainError>> SubmitAsync(
        SubmitApplication command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return RunCommandAsync<SubmitApplicationHandler, LoanApplicationId>(
            (handler, token) => handler.HandleAsync(command, token), cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<DecisionView, DomainError>> DecideAsync(
        DecideApplication command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return RunCommandAsync<DecideApplicationHandler, DecisionView>(
            (handler, token) => handler.HandleAsync(command, token), cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<Unit, DomainError>> AcceptTermsAsync(AcceptTerms command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return RunCommandAsync<AcceptTermsHandler, Unit>(
            (handler, token) => handler.HandleAsync(command, token), cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<Unit, DomainError>> WithdrawAsync(
        WithdrawApplication command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return RunCommandAsync<WithdrawApplicationHandler, Unit>(
            (handler, token) => handler.HandleAsync(command, token), cancellationToken);
    }

    /// <inheritdoc />
    public async Task<ApplicationView?> GetAsync(LoanApplicationId id, CancellationToken cancellationToken)
    {
        var scope = _scopes.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            return await scope.ServiceProvider.GetRequiredService<GetApplicationHandler>()
                .HandleAsync(id, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<ApplicationView>, DomainError>> ListAsync(
        ApplicationListFilters filters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filters);

        var scope = _scopes.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            return await scope.ServiceProvider.GetRequiredService<ListApplicationsHandler>()
                .HandleAsync(filters, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private async Task<Result<TResult, DomainError>> RunCommandAsync<THandler, TResult>(
        Func<THandler, CancellationToken, Task<Result<TResult, DomainError>>> run,
        CancellationToken cancellationToken)
        where THandler : notnull
    {
        for (var attempt = 1; ; attempt++)
        {
            Result<TResult, DomainError> result;
            var scope = _scopes.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
            {
                result = await run(scope.ServiceProvider.GetRequiredService<THandler>(), cancellationToken)
                    .ConfigureAwait(false);
            }

            if (result.IsSuccess || result.Error is not ConcurrencyConflict || attempt >= MaxAttempts)
            {
                return result;
            }
        }
    }
}
