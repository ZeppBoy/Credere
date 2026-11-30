using Credere.Core.Results;
using Credere.Modules.Servicing.Contracts;
using Credere.Modules.Servicing.Domain;
using Credere.Modules.Servicing.Infrastructure;

namespace Credere.Modules.Servicing.Application.Commands.RegisterDisbursementIntent;

internal sealed class RegisterDisbursementIntentHandler(ServicingCommandRunner runner)
{
    internal Task<Result<DisbursementIntentView, DomainError>> HandleAsync(
        RegisterDisbursementIntent command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        return runner.RunAsync(
            ReceiptHandler.RegisterDisbursementIntent, command.CommandId, nameof(DisbursementIntent), command.SourceReference,
            (repository, token) => RegisterAsync(command, repository, token),
            cancellationToken, reconcileConflict: true);
    }

    private static async Task<Result<DisbursementIntentView, DomainError>> RegisterAsync(
        RegisterDisbursementIntent command, ServicingRepository repository, CancellationToken cancellationToken)
    {
        var error = Validate(command);
        if (error is not null)
        {
            return Result<DisbursementIntentView, DomainError>.Failure(error);
        }

        var existing = await repository.FindIntentBySourceAsync(
            command.SourceReference, command.AcceptedTermsVersion, cancellationToken).ConfigureAwait(false);
        if (existing is not null)
        {
            if (!string.Equals(existing.Product, command.Product, StringComparison.Ordinal) || existing.Terms != command.Terms)
            {
                return Result<DisbursementIntentView, DomainError>.Failure(
                    new ConflictingTerms("The accepted application and terms version already have a different disbursement intent."));
            }

            return Result<DisbursementIntentView, DomainError>.Success(ToView(existing));
        }

        var intent = new DisbursementIntent(
            new DisbursementIntentId(Guid.NewGuid()), command.SourceReference,
            command.AcceptedTermsVersion, command.Product, command.Terms);
        repository.AddIntent(intent);
        return Result<DisbursementIntentView, DomainError>.Success(ToView(intent));
    }

    private static ValidationError? Validate(RegisterDisbursementIntent command)
    {
        if (command.SourceReference == Guid.Empty)
        {
            return new ValidationError("sourceReference", "must not be empty");
        }

        if (command.AcceptedTermsVersion <= 0)
        {
            return new ValidationError("acceptedTermsVersion", "must be positive");
        }

        if (string.IsNullOrWhiteSpace(command.Product))
        {
            return new ValidationError("product", "must not be empty");
        }

        if (command.Terms is null)
        {
            return new ValidationError("terms", "must be supplied");
        }

        if (command.Terms.Principal is null || command.Terms.Principal.Amount <= 0m)
        {
            return new ValidationError("principal", "must be positive");
        }

        if (command.Terms.NominalRate is null || command.Terms.NominalRate.Value > 100m)
        {
            return new ValidationError("nominalRate", "must be between 0% and 100%");
        }

        return command.Terms.Term is null ? new ValidationError("term", "must be supplied") : null;
    }

    private static DisbursementIntentView ToView(DisbursementIntent intent) =>
        new(intent.Id, intent.SourceReference, intent.AcceptedTermsVersion, intent.Product, intent.Terms, intent.State, intent.LoanId);
}
