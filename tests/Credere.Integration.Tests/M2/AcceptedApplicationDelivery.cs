using Credere.Modules.Origination.IntegrationEvents;
using Credere.Modules.Servicing;
using Credere.Modules.Servicing.Application.Commands.RegisterDisbursementIntent;
using Credere.Modules.Servicing.Contracts;
using Credere.Shared.IntegrationEvents;

namespace Credere.Integration.Tests.M2;

/// <summary>Implements the test-host handoff defined in ADR-0011.</summary>
internal sealed class AcceptedApplicationDelivery(IServicingModule servicing) : IIntegrationEventHandler<ApplicationAccepted>
{
    public async Task HandleAsync(ApplicationAccepted integrationEvent, CancellationToken cancellationToken)
    {
        var terms = integrationEvent.AcceptedTerms;
        var command = new RegisterDisbursementIntent(
            integrationEvent.EventId,
            integrationEvent.ApplicationId.Value,
            integrationEvent.TermsVersion,
            integrationEvent.Product.Value,
            new AcceptedLoanTerms(terms.Principal, terms.NominalRate, terms.Term),
            integrationEvent.CorrelationId);

        var result = await servicing.RegisterDisbursementIntentAsync(command, cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            throw new InvalidOperationException($"The accepted application could not be delivered: {result.Error.Code}.");
        }
    }
}
