using Credere.Modules.Origination.Application;
using Credere.Modules.Origination.Application.Commands.DecideApplication;
using Credere.Modules.Origination.Contracts;
using FluentAssertions;
using Xunit;
using static Credere.Modules.Origination.Tests.Domain.ApplicationSamples;

namespace Credere.Modules.Origination.Tests.Application;

public sealed class CommandReceiptsTests
{
    [Fact]
    public void Roundtrip_ApprovedDecision_RestoresEveryField()
    {
        var view = new DecisionView(
            SampleApplicationId, DecisionOutcome.Approve, "Meets the underwriting rules.", FinalTerms(), 1, LoanApplicationState.Approved);

        var restored = CommandReceipts.Deserialize<DecisionView>(CommandReceipts.Serialize(view));

        restored.Should().Be(view);
    }

    [Fact]
    public void Roundtrip_DeclinedDecision_KeepsTheAbsentTermsAbsent()
    {
        var view = new DecisionView(
            SampleApplicationId, DecisionOutcome.Decline, "Too risky.", null, 0, LoanApplicationState.Declined);

        var restored = CommandReceipts.Deserialize<DecisionView>(CommandReceipts.Serialize(view));

        restored.Should().Be(view);
        restored.FinalTerms.Should().BeNull();
    }

    [Fact]
    public void Roundtrip_ApplicationId_RestoresTheSameId()
    {
        var restored = CommandReceipts.Deserialize<LoanApplicationId>(CommandReceipts.Serialize(SampleApplicationId));

        restored.Should().Be(SampleApplicationId);
    }

    [Fact]
    public void Deserialize_OutcomeOfAnotherHandler_Throws()
    {
        var act = () => CommandReceipts.Deserialize<DecisionView>(CommandReceipts.Serialize(SampleApplicationId));

        act.Should().Throw<Exception>();
    }

    [Fact]
    public void Deserialize_Null_Throws()
    {
        var act = () => CommandReceipts.Deserialize<DecisionView>("null");

        act.Should().Throw<InvalidOperationException>().WithMessage("*null*");
    }
}
