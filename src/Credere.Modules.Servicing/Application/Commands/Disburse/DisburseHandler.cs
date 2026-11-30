using Credere.Core.Rates;
using Credere.Core.Results;
using Credere.Core.Schedules;
using Credere.Modules.Servicing.Contracts;
using Credere.Modules.Servicing.Domain;
using Credere.Modules.Servicing.Infrastructure;

namespace Credere.Modules.Servicing.Application.Commands.Disburse;

internal sealed class DisburseHandler(
    ServicingCommandRunner runner, ServicingOptions options, IInterestCalculator calculator)
{
    internal Task<Result<LoanId, DomainError>> HandleAsync(Disburse command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return runner.RunAsync(
            ReceiptHandler.Disburse, command.CommandId, nameof(DisbursementIntent), command.IntentId.Value,
            (repository, token) => DisburseAsync(command, repository, token),
            cancellationToken, reconcileConflict: true);
    }

    private async Task<Result<LoanId, DomainError>> DisburseAsync(
        Disburse command, ServicingRepository repository, CancellationToken cancellationToken)
    {
        var dateError = BusinessDates.Validate(command.DisbursementDate, "disbursementDate")
            ?? BusinessDates.Validate(command.FirstPaymentDate, "firstPaymentDate");
        if (dateError is not null)
        {
            return Result<LoanId, DomainError>.Failure(dateError);
        }

        var intent = await repository.FindIntentAsync(command.IntentId, cancellationToken).ConfigureAwait(false);
        if (intent is null)
        {
            return Result<LoanId, DomainError>.Failure(new NotFound(nameof(DisbursementIntent), command.IntentId.Value));
        }

        if (intent.State != DisbursementIntentState.Pending)
        {
            return Result<LoanId, DomainError>.Failure(
                new InvalidStateTransition(intent.State.ToString(), nameof(Disburse), "the intent already has a loan"));
        }

        var product = options.FindProduct(intent.Product);
        if (product is null)
        {
            return Result<LoanId, DomainError>.Failure(new ValidationError("product", "has no Servicing configuration"));
        }

        var terms = intent.Terms;
        var rate = FixedRate.Create(terms.NominalRate, product.DayCount);
        if (!rate.IsSuccess)
        {
            return Result<LoanId, DomainError>.Failure(rate.Error);
        }

        var request = ScheduleRequest.Create(
            terms.Principal, rate.Value, terms.Term, command.DisbursementDate, command.FirstPaymentDate, product.Frequency);
        if (!request.IsSuccess)
        {
            return Result<LoanId, DomainError>.Failure(request.Error);
        }

        var schedule = Generator(product.Repayment).Generate(request.Value);
        if (!schedule.IsSuccess)
        {
            return Result<LoanId, DomainError>.Failure(schedule.Error);
        }

        var id = new LoanId(Guid.NewGuid());
        var loan = Loan.Disburse(command, id, intent, product, schedule.Value);
        if (!loan.IsSuccess)
        {
            return Result<LoanId, DomainError>.Failure(loan.Error);
        }

        var marked = intent.MarkDisbursed(id);
        if (!marked.IsSuccess)
        {
            return Result<LoanId, DomainError>.Failure(marked.Error);
        }

        repository.AddLoan(loan.Value);
        repository.UpdateIntent(intent);
        var @event = LoanIntegrationEvents.Map(loan.Value.UncommittedEvents.Single())
            ?? throw new InvalidOperationException("Disbursement must publish an integration event.");
        repository.Enqueue(@event);
        return Result<LoanId, DomainError>.Success(id);
    }

    private IScheduleGenerator Generator(RepaymentType repayment) => repayment switch
    {
        RepaymentType.Annuity => new AnnuityScheduleGenerator(calculator),
        RepaymentType.Differentiated => new DifferentiatedScheduleGenerator(calculator),
        RepaymentType.InterestOnlyBullet => new BulletScheduleGenerator(calculator, capitaliseInterest: false),
        _ => throw new InvalidOperationException($"Unsupported repayment type '{repayment}'."),
    };
}
