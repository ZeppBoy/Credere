using Credere.Core.Results;
using Credere.Core.Schedules;
using Credere.Modules.Servicing.Application.Commands.AccrueInterest;
using Credere.Modules.Servicing.Application.Commands.Activate;
using Credere.Modules.Servicing.Application.Commands.ApplyAging;
using Credere.Modules.Servicing.Application.Commands.Disburse;
using Credere.Modules.Servicing.Application.Commands.ExecutePayoff;
using Credere.Modules.Servicing.Application.Commands.RecordPayment;
using Credere.Modules.Servicing.Application.Commands.Recover;
using Credere.Modules.Servicing.Application.Commands.RegisterDisbursementIntent;
using Credere.Modules.Servicing.Application.Commands.Restructure;
using Credere.Modules.Servicing.Application.Commands.WriteOff;
using Credere.Modules.Servicing.Application.Queries.GetLoan;
using Credere.Modules.Servicing.Application.Queries.GetLoanTimeline;
using Credere.Modules.Servicing.Application.Queries.ListDisbursementIntents;
using Credere.Modules.Servicing.Application.Queries.ListLoans;
using Credere.Modules.Servicing.Application.Queries.QuotePayoff;
using Credere.Modules.Servicing.Contracts;
using Credere.Modules.Servicing.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Credere.Modules.Servicing.Application;

/// <summary>The facade. Each invocation resolves its query or handler within a separate scope.</summary>
internal sealed class ServicingModule(IServiceScopeFactory scopeFactory) : IServicingModule
{
    public Task<Result<DisbursementIntentView, DomainError>> RegisterDisbursementIntentAsync(RegisterDisbursementIntent command, CancellationToken cancellationToken) =>
        InScopeAsync((provider, token) => provider.GetRequiredService<RegisterDisbursementIntentHandler>().HandleAsync(command, token), cancellationToken);

    public Task<Result<LoanId, DomainError>> DisburseAsync(Disburse command, CancellationToken cancellationToken) =>
        InScopeAsync((provider, token) => provider.GetRequiredService<DisburseHandler>().HandleAsync(command, token), cancellationToken);

    public Task<Result<Unit, DomainError>> ActivateAsync(Activate command, CancellationToken cancellationToken) =>
        InScopeAsync((provider, token) => provider.GetRequiredService<ActivateHandler>().HandleAsync(command, token), cancellationToken);

    public Task<Result<AccrualResult, DomainError>> AccrueInterestAsync(AccrueInterest command, CancellationToken cancellationToken) =>
        InScopeAsync((provider, token) => provider.GetRequiredService<AccrueInterestHandler>().HandleAsync(command, token), cancellationToken);

    public Task<Result<PaymentResult, DomainError>> RecordPaymentAsync(RecordPayment command, CancellationToken cancellationToken) =>
        InScopeAsync((provider, token) => provider.GetRequiredService<RecordPaymentHandler>().HandleAsync(command, token), cancellationToken);

    public Task<Result<AgingResult, DomainError>> ApplyAgingAsync(ApplyAging command, CancellationToken cancellationToken) =>
        InScopeAsync((provider, token) => provider.GetRequiredService<ApplyAgingHandler>().HandleAsync(command, token), cancellationToken);

    public Task<Result<PayoffQuote, DomainError>> QuotePayoffAsync(QuotePayoff query, CancellationToken cancellationToken) =>
        InScopeAsync((provider, token) => provider.GetRequiredService<QuotePayoffHandler>().HandleAsync(query, token), cancellationToken);

    public Task<Result<PayoffResult, DomainError>> ExecutePayoffAsync(ExecutePayoff command, CancellationToken cancellationToken) =>
        InScopeAsync((provider, token) => provider.GetRequiredService<ExecutePayoffHandler>().HandleAsync(command, token), cancellationToken);

    public Task<Result<Unit, DomainError>> WriteOffAsync(WriteOff command, CancellationToken cancellationToken) =>
        InScopeAsync((provider, token) => provider.GetRequiredService<WriteOffHandler>().HandleAsync(command, token), cancellationToken);

    public Task<Result<Unit, DomainError>> RestructureAsync(Restructure command, CancellationToken cancellationToken) =>
        InScopeAsync((provider, token) => provider.GetRequiredService<RestructureHandler>().HandleAsync(command, token), cancellationToken);

    public Task<Result<Unit, DomainError>> RecoverAsync(Recover command, CancellationToken cancellationToken) =>
        InScopeAsync((provider, token) => provider.GetRequiredService<RecoverHandler>().HandleAsync(command, token), cancellationToken);

    public Task<LoanView?> GetAsync(LoanId id, CancellationToken cancellationToken) =>
        InScopeAsync((provider, token) => provider.GetRequiredService<ServicingReader>().GetLoanAsync(id, token), cancellationToken);

    public Task<AmortizationSchedule?> GetScheduleAsync(LoanId id, CancellationToken cancellationToken) =>
        InScopeAsync((provider, token) => provider.GetRequiredService<ServicingReader>().GetScheduleAsync(id, token), cancellationToken);

    /// <summary>
    /// Lists loans newest disbursement first, with ID as the tie-breaker. Both date bounds are inclusive.
    /// A null state list matches every state, and an empty list matches none.
    /// </summary>
    public Task<Result<IReadOnlyList<LoanView>, DomainError>> ListAsync(LoanListFilters filters, CancellationToken cancellationToken) =>
        InScopeAsync((provider, token) => provider.GetRequiredService<ListLoansHandler>().HandleAsync(filters, token), cancellationToken);

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<DisbursementIntentView>, DomainError>> ListDisbursementIntentsAsync(
        DisbursementIntentFilters filters, CancellationToken cancellationToken) =>
        InScopeAsync((provider, token) => provider.GetRequiredService<ListDisbursementIntentsHandler>()
            .HandleAsync(filters, token), cancellationToken);

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<LoanTimelineEntry>, DomainError>> GetLoanTimelineAsync(
        LoanId id, int limit, int offset, CancellationToken cancellationToken) =>
        InScopeAsync((provider, token) => provider.GetRequiredService<GetLoanTimelineHandler>()
            .HandleAsync(id, limit, offset, token), cancellationToken);

    public Task<DisbursementIntentView?> GetDisbursementIntentAsync(
        DisbursementIntentId id, CancellationToken cancellationToken) =>
        InScopeAsync((provider, token) => provider.GetRequiredService<ServicingReader>().GetIntentAsync(id, token), cancellationToken);

    private async Task<T> InScopeAsync<T>(
        Func<IServiceProvider, CancellationToken, Task<T>> execute, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        return await execute(scope.ServiceProvider, cancellationToken).ConfigureAwait(false);
    }
}
