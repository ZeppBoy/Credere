using Credere.Modules.Origination.Application;
using Credere.Modules.Origination.Contracts;
using Credere.Modules.Origination.Domain;
using Credere.Modules.Origination.Domain.Events;
using FluentAssertions;
using Xunit;
using static Credere.Modules.Origination.Tests.Domain.ApplicationSamples;
using Published = Credere.Modules.Origination.IntegrationEvents;

namespace Credere.Modules.Origination.Tests.Application;

public sealed class IntegrationEventMapperTests
{
    [Fact]
    public void Map_Submitted_CarriesTheApplicantTheProductAndTheRequestedTerms()
    {
        var application = Submitted();

        var mapped = IntegrationEventMapper.Map(application.UncommittedEvents.Single());

        var published = mapped.Should().BeOfType<Published.ApplicationSubmitted>().Which;
        published.ApplicationId.Should().Be(SampleApplicationId);
        published.Applicant.Should().Be(Applicant());
        published.Product.Should().Be(Product());
        published.Terms.Should().Be(RequestedTerms());
        published.SubmittedAt.Should().Be(SubmittedAt);
        published.CorrelationId.Should().Be(CorrelationId);
        published.EventId.Should().NotBeEmpty();
    }

    [Fact]
    public void Map_Approved_CarriesTheFinalTermsAndTheirVersion()
    {
        var application = InState(LoanApplicationState.Approved);

        var mapped = IntegrationEventMapper.Map(application.UncommittedEvents[^1]);

        var published = mapped.Should().BeOfType<Published.ApplicationDecided>().Which;
        published.Outcome.Should().Be(DecisionOutcome.Approve);
        published.FinalTerms.Should().Be(FinalTerms());
        published.TermsVersion.Should().Be(1);
        published.Rationale.Should().Be("Meets the underwriting rules.");
        published.DecidedAt.Should().Be(Later);
    }

    [Theory]
    [InlineData(LoanApplicationState.Declined, DecisionOutcome.Decline)]
    [InlineData(LoanApplicationState.UnderReview, DecisionOutcome.HumanReview)]
    public void Map_DeclinedOrSentToReview_CarriesNoTermsAndNoVersion(LoanApplicationState state, DecisionOutcome outcome)
    {
        var application = InState(state);

        var mapped = IntegrationEventMapper.Map(application.UncommittedEvents[^1]);

        var published = mapped.Should().BeOfType<Published.ApplicationDecided>().Which;
        published.Outcome.Should().Be(outcome);
        published.FinalTerms.Should().BeNull();
        published.TermsVersion.Should().BeNull();
    }

    [Fact]
    public void Map_Accepted_CarriesTheAcceptedTermsTheirVersionAndTheProduct()
    {
        var application = InState(LoanApplicationState.AcceptedByBorrower);

        var mapped = IntegrationEventMapper.Map(application.UncommittedEvents[^1]);

        var published = mapped.Should().BeOfType<Published.ApplicationAccepted>().Which;
        published.AcceptedTerms.Should().Be(FinalTerms());
        published.TermsVersion.Should().Be(1);
        published.Product.Should().Be(Product());
        published.AcceptedAt.Should().Be(Later);
    }

    [Fact]
    public void Map_Withdrawn_CarriesTheReason()
    {
        var application = InState(LoanApplicationState.Withdrawn);

        var mapped = IntegrationEventMapper.Map(application.UncommittedEvents[^1]);

        var published = mapped.Should().BeOfType<Published.ApplicationWithdrawn>().Which;
        published.Reason.Should().Be("The applicant changed their mind.");
        published.WithdrawnAt.Should().Be(Later);
    }

    [Fact]
    public void Map_EveryCall_GivesANewEventId()
    {
        var domainEvent = Submitted().UncommittedEvents.Single();

        var first = IntegrationEventMapper.Map(domainEvent);
        var second = IntegrationEventMapper.Map(domainEvent);

        first.EventId.Should().NotBe(second.EventId);
    }

    [Fact]
    public void Map_DomainEventWithoutAnIntegrationEvent_Throws()
    {
        var act = () => IntegrationEventMapper.Map(new UnmappedEvent(SampleApplicationId, SubmittedAt, CommandId, CorrelationId));

        act.Should().Throw<InvalidOperationException>().WithMessage("*UnmappedEvent has no integration event*");
    }

    private sealed record UnmappedEvent(
        LoanApplicationId ApplicationId,
        NodaTime.Instant OccurredAt,
        Guid CommandId,
        Guid CorrelationId) : LoanApplicationEvent(ApplicationId, OccurredAt, CommandId, CorrelationId);
}
