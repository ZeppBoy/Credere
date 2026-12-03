using Credere.Modules.Origination.Contracts;
using Credere.Modules.Origination.Domain.Events;
using Credere.Shared.IntegrationEvents;
using Published = Credere.Modules.Origination.IntegrationEvents;

namespace Credere.Modules.Origination.Application;

/// <summary>
/// Maps the domain events a command raised to the public integration events that go to the outbox (ADR-0005). Domain
/// events stay internal to the module (AGENTS.md section 6).
/// </summary>
internal static class IntegrationEventMapper
{
    /// <summary>Builds the integration event for a domain event.</summary>
    /// <param name="domainEvent">An event the aggregate raised.</param>
    /// <returns>
    /// The integration event, with a new <c>EventId</c>. The command's receipt stops a repeated command from reaching
    /// this point twice, so the id need not be derived from the command.
    /// </returns>
    /// <exception cref="InvalidOperationException">The domain event has no integration event.</exception>
    internal static IIntegrationEvent Map(LoanApplicationEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);

        return domainEvent switch
        {
            ApplicationSubmitted submitted => new Published.ApplicationSubmitted(
                Guid.NewGuid(),
                submitted.ApplicationId,
                submitted.Applicant,
                submitted.Product,
                submitted.Terms,
                submitted.OccurredAt,
                submitted.CorrelationId),
            ApplicationApproved approved => new Published.ApplicationDecided(
                Guid.NewGuid(),
                approved.ApplicationId,
                DecisionOutcome.Approve,
                approved.Rationale,
                approved.FinalTerms,
                approved.TermsVersion,
                approved.OccurredAt,
                approved.CorrelationId),
            ApplicationDeclined declined => new Published.ApplicationDecided(
                Guid.NewGuid(),
                declined.ApplicationId,
                DecisionOutcome.Decline,
                declined.Rationale,
                FinalTerms: null,
                TermsVersion: null,
                declined.OccurredAt,
                declined.CorrelationId),
            ApplicationSentToReview review => new Published.ApplicationDecided(
                Guid.NewGuid(),
                review.ApplicationId,
                DecisionOutcome.HumanReview,
                review.Rationale,
                FinalTerms: null,
                TermsVersion: null,
                review.OccurredAt,
                review.CorrelationId),
            ApplicationAccepted accepted => new Published.ApplicationAccepted(
                Guid.NewGuid(),
                accepted.ApplicationId,
                accepted.Product,
                accepted.TermsVersion,
                accepted.AcceptedTerms,
                accepted.OccurredAt,
                accepted.CorrelationId),
            ApplicationWithdrawn withdrawn => new Published.ApplicationWithdrawn(
                Guid.NewGuid(),
                withdrawn.ApplicationId,
                withdrawn.Reason,
                withdrawn.OccurredAt,
                withdrawn.CorrelationId),
            _ => throw new InvalidOperationException($"{domainEvent.GetType().Name} has no integration event."),
        };
    }
}
