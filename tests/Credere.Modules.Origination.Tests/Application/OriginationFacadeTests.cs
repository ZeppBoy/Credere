using Credere.Core.Results;
using Credere.Core.Schedules;
using Credere.Core.ValueObjects;
using Credere.Modules.Origination.Application.Commands.AcceptTerms;
using Credere.Modules.Origination.Application.Commands.DecideApplication;
using Credere.Modules.Origination.Application.Commands.SubmitApplication;
using Credere.Modules.Origination.Application.Commands.WithdrawApplication;
using Credere.Modules.Origination.Application.Queries.GetApplication;
using Credere.Modules.Origination.Application.Queries.ListApplications;
using Credere.Modules.Origination.Contracts;
using Credere.Modules.Origination.Infrastructure;
using Credere.Modules.Origination.Infrastructure.Serialization;
using Credere.Modules.Origination.Tests.Infrastructure;
using Credere.Shared.IntegrationEvents;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using Xunit;
using static Credere.Modules.Origination.Tests.Domain.ApplicationSamples;
using static Credere.Modules.Origination.Tests.Infrastructure.PersistenceSamples;
using Published = Credere.Modules.Origination.IntegrationEvents;

namespace Credere.Modules.Origination.Tests.Application;

/// <summary>
/// The facade end to end over a real SQL Server: the transaction that writes state, history, outbox and receipt, and
/// the behaviour of retried and concurrent commands (ADR-0004, ADR-0005, ADR-0007).
/// </summary>
[Collection(SqlServerTestGroup.Name)]
[Trait("Requires", "Docker")]
public sealed class OriginationFacadeTests : IAsyncDisposable
{
    private const int Duplicates = 12;
    private const int Rounds = 10;

    private static readonly Instant Now = Instant.FromUtc(2026, 11, 30, 9, 0);

    private readonly SqlServerFixture _fixture;
    private readonly OriginationHost _host;

    public OriginationFacadeTests(SqlServerFixture fixture)
    {
        _fixture = fixture;
        _host = new OriginationHost(fixture, new FakeClock(Now));
    }

    private IOriginationModule Module => _host.Module;

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task Submit_ValidApplication_StoresItWithOneHistoryRowOneReceiptAndOneEvent()
    {
        var command = NewSubmit();

        var result = await Module.SubmitAsync(command, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var id = result.Value;
        var view = await Module.GetAsync(id, CancellationToken.None);
        view.Should().NotBeNull();
        view!.State.Should().Be(LoanApplicationState.Submitted);
        view.Applicant.Should().Be(command.Applicant);
        view.Product.Should().Be(command.Product);
        view.RequestedTerms.Should().Be(command.Terms);
        view.SubmittedAt.Should().Be(Now);
        (await HistoryTypesAsync(id)).Should().Equal("ApplicationSubmitted");
        (await ReceiptCountAsync(ReceiptHandler.SubmitApplication, command.CommandId)).Should().Be(1);
        var published = (await PublishedAsync(id)).Should().ContainSingle().Which
            .Should().BeOfType<Published.ApplicationSubmitted>().Which;
        published.ApplicationId.Should().Be(id);
        published.Applicant.Should().Be(command.Applicant);
        published.Terms.Should().Be(command.Terms);
        published.SubmittedAt.Should().Be(Now);
        published.CorrelationId.Should().Be(command.CorrelationId);
    }

    [Fact]
    public async Task FullLifecycle_SubmitApproveAccept_PublishesEachEventOnceWithTheDecidedTerms()
    {
        var id = await SubmitAsync();
        var terms = FinalTerms(principal: 9_500m, ratePercent: 6.25m);

        var decision = await Module.DecideAsync(Approve(id, terms), CancellationToken.None);
        var accepted = await Module.AcceptTermsAsync(Accept(id, termsVersion: 1), CancellationToken.None);

        decision.IsSuccess.Should().BeTrue();
        decision.Value.Should().Be(new DecisionView(
            id, DecisionOutcome.Approve, "Meets the underwriting rules.", terms, 1, LoanApplicationState.Approved));
        accepted.IsSuccess.Should().BeTrue();
        var view = (await Module.GetAsync(id, CancellationToken.None))!;
        view.State.Should().Be(LoanApplicationState.AcceptedByBorrower);
        view.DecidedTerms.Should().Be(terms);
        (await HistoryTypesAsync(id)).Should().Equal("ApplicationSubmitted", "ApplicationApproved", "ApplicationAccepted");
        var events = await PublishedAsync(id);
        events.Select(item => item.GetType().Name).Should().BeEquivalentTo(
            "ApplicationSubmitted", "ApplicationDecided", "ApplicationAccepted");
        var decided = events.OfType<Published.ApplicationDecided>().Single();
        decided.Outcome.Should().Be(DecisionOutcome.Approve);
        decided.FinalTerms.Should().Be(terms);
        decided.TermsVersion.Should().Be(1);
        var handoff = events.OfType<Published.ApplicationAccepted>().Single();
        handoff.AcceptedTerms.Should().Be(terms);
        handoff.TermsVersion.Should().Be(1);
        handoff.Product.Should().Be(view.Product);
        events.Select(item => item.EventId).Should().OnlyHaveUniqueItems();
    }

    [Theory]
    [InlineData(DecisionOutcome.Decline)]
    [InlineData(DecisionOutcome.HumanReview)]
    public async Task Decide_DeclineOrReview_ReturnsTheStateAndPublishesDecidedWithoutTerms(DecisionOutcome outcome)
    {
        var id = await SubmitAsync();

        var result = await Module.DecideAsync(Decide(id, outcome, "Debt payments are too high."), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.FinalTerms.Should().BeNull();
        result.Value.TermsVersion.Should().Be(0);
        result.Value.State.Should().Be(
            outcome == DecisionOutcome.Decline ? LoanApplicationState.Declined : LoanApplicationState.UnderReview);
        var decided = (await PublishedAsync(id)).OfType<Published.ApplicationDecided>().Single();
        decided.Outcome.Should().Be(outcome);
        decided.FinalTerms.Should().BeNull();
        decided.TermsVersion.Should().BeNull();
    }

    [Fact]
    public async Task Withdraw_SubmittedApplication_PublishesWithdrawnAndRejectsLaterCommands()
    {
        var id = await SubmitAsync();

        var withdrawn = await Module.WithdrawAsync(Withdraw(id, "Found another lender."), CancellationToken.None);
        var decided = await Module.DecideAsync(Approve(id), CancellationToken.None);

        withdrawn.IsSuccess.Should().BeTrue();
        decided.IsSuccess.Should().BeFalse();
        decided.Error.Should().BeOfType<InvalidStateTransition>();
        (await Module.GetAsync(id, CancellationToken.None))!.State.Should().Be(LoanApplicationState.Withdrawn);
        var published = (await PublishedAsync(id)).OfType<Published.ApplicationWithdrawn>().Should().ContainSingle().Which;
        published.Reason.Should().Be("Found another lender.");
    }

    [Fact]
    public async Task Submit_SameCommandTwice_ReturnsTheSameIdAndStoresOneApplication()
    {
        var command = NewSubmit();

        var first = await Module.SubmitAsync(command, CancellationToken.None);
        var second = await Module.SubmitAsync(command, CancellationToken.None);

        first.IsSuccess.Should().BeTrue();
        second.Should().Be(first);
        (await ListAsync(command.Product)).Should().ContainSingle();
        (await PublishedAsync(first.Value)).Should().ContainSingle();
        (await HistoryTypesAsync(first.Value)).Should().ContainSingle();
    }

    [Fact]
    public async Task Decide_SameCommandTwice_ReturnsTheSameViewAndPublishesOnce()
    {
        var id = await SubmitAsync();
        var command = Approve(id);

        var first = await Module.DecideAsync(command, CancellationToken.None);
        var second = await Module.DecideAsync(command, CancellationToken.None);

        first.IsSuccess.Should().BeTrue();
        second.Should().Be(first);
        (await PublishedAsync(id)).OfType<Published.ApplicationDecided>().Should().ContainSingle();
        (await HistoryTypesAsync(id)).Should().Equal("ApplicationSubmitted", "ApplicationApproved");
    }

    [Fact]
    public async Task Decide_RepeatedAfterTheApplicationMovedOn_ReturnsTheStoredViewNotATransitionError()
    {
        var id = await SubmitAsync();
        var command = Approve(id);
        var first = await Module.DecideAsync(command, CancellationToken.None);
        (await Module.AcceptTermsAsync(Accept(id, 1), CancellationToken.None)).IsSuccess.Should().BeTrue();

        var repeated = await Module.DecideAsync(command, CancellationToken.None);

        repeated.Should().Be(first);
        repeated.Value.State.Should().Be(LoanApplicationState.Approved, "the receipt holds the outcome the first run returned");
    }

    [Fact]
    public async Task AcceptTerms_SameCommandTwice_PublishesTheHandoffOnce()
    {
        var id = await SubmitAndApproveAsync();
        var command = Accept(id, 1);

        var first = await Module.AcceptTermsAsync(command, CancellationToken.None);
        var second = await Module.AcceptTermsAsync(command, CancellationToken.None);

        first.IsSuccess.Should().BeTrue();
        second.IsSuccess.Should().BeTrue();
        (await PublishedAsync(id)).OfType<Published.ApplicationAccepted>().Should().ContainSingle();
        (await HistoryTypesAsync(id)).Should().HaveCount(3);
    }

    [Fact]
    public async Task AcceptTerms_AnotherCommandAfterAcceptance_IsRejectedAndPublishesNothingMore()
    {
        var id = await SubmitAndApproveAsync();
        (await Module.AcceptTermsAsync(Accept(id, 1), CancellationToken.None)).IsSuccess.Should().BeTrue();

        var second = await Module.AcceptTermsAsync(Accept(id, 1), CancellationToken.None);

        second.IsSuccess.Should().BeFalse();
        second.Error.Should().BeOfType<InvalidStateTransition>();
        (await PublishedAsync(id)).OfType<Published.ApplicationAccepted>().Should().ContainSingle();
    }

    [Fact]
    public async Task Withdraw_SameCommandTwice_PublishesOnce()
    {
        var id = await SubmitAsync();
        var command = Withdraw(id, "No longer needed.");

        var first = await Module.WithdrawAsync(command, CancellationToken.None);
        var second = await Module.WithdrawAsync(command, CancellationToken.None);

        first.IsSuccess.Should().BeTrue();
        second.IsSuccess.Should().BeTrue();
        (await PublishedAsync(id)).OfType<Published.ApplicationWithdrawn>().Should().ContainSingle();
    }

    [Fact]
    public async Task Submit_ConcurrentDuplicatesOfOneCommand_ReturnOneIdAndStoreOnce()
    {
        var command = NewSubmit();

        var results = await Task.WhenAll(Enumerable.Range(0, Duplicates)
            .Select(_ => Task.Run(() => Module.SubmitAsync(command, CancellationToken.None))));

        results.Should().OnlyContain(result => result.IsSuccess);
        var id = results[0].Value;
        results.Select(result => result.Value).Should().OnlyContain(candidate => candidate == id);
        (await ListAsync(command.Product)).Should().ContainSingle().Which.Id.Should().Be(id);
        (await PublishedAsync(id)).Should().ContainSingle();
        (await HistoryTypesAsync(id)).Should().ContainSingle();
        (await ReceiptCountAsync(ReceiptHandler.SubmitApplication, command.CommandId)).Should().Be(1);
    }

    [Fact]
    public async Task Decide_ConcurrentDuplicatesOfOneCommand_ReturnOneViewAndPublishOnce()
    {
        // A duplicate can read no receipt and then load the state the winner committed. Several rounds make that
        // interleaving likely, so a handler that answers it with InvalidStateTransition fails here.
        for (var round = 0; round < Rounds; round++)
        {
            var id = await SubmitAsync();
            var command = Approve(id);

            var results = await Task.WhenAll(Enumerable.Range(0, Duplicates)
                .Select(_ => Task.Run(() => Module.DecideAsync(command, CancellationToken.None))));

            results.Should().OnlyContain(result => result.IsSuccess);
            results.Select(result => result.Value).Distinct().Should().ContainSingle();
            (await PublishedAsync(id)).OfType<Published.ApplicationDecided>().Should().ContainSingle();
            (await HistoryTypesAsync(id)).Should().Equal("ApplicationSubmitted", "ApplicationApproved");
        }
    }

    [Fact]
    public async Task AcceptTerms_ConcurrentDuplicatesOfOneCommand_PublishTheHandoffOnce()
    {
        for (var round = 0; round < Rounds; round++)
        {
            var id = await SubmitAndApproveAsync();
            var command = Accept(id, 1);

            var results = await Task.WhenAll(Enumerable.Range(0, Duplicates)
                .Select(_ => Task.Run(() => Module.AcceptTermsAsync(command, CancellationToken.None))));

            results.Should().OnlyContain(result => result.IsSuccess);
            (await PublishedAsync(id)).OfType<Published.ApplicationAccepted>().Should().ContainSingle();
            (await HistoryTypesAsync(id)).Should().HaveCount(3);
        }
    }

    [Fact]
    public async Task Withdraw_ConcurrentDuplicatesOfOneCommand_PublishOnce()
    {
        for (var round = 0; round < Rounds; round++)
        {
            var id = await SubmitAsync();
            var command = Withdraw(id, "No longer needed.");

            var results = await Task.WhenAll(Enumerable.Range(0, Duplicates)
                .Select(_ => Task.Run(() => Module.WithdrawAsync(command, CancellationToken.None))));

            results.Should().OnlyContain(result => result.IsSuccess);
            (await PublishedAsync(id)).OfType<Published.ApplicationWithdrawn>().Should().ContainSingle();
        }
    }

    [Fact]
    public async Task Decide_ApproveRacingDeclineOnOneApplication_OneWinsAndTheLoserIsToldTheTransitionIsInvalid()
    {
        for (var round = 0; round < 6; round++)
        {
            var id = await SubmitAsync();

            var results = await Task.WhenAll(
                Task.Run(() => Module.DecideAsync(Approve(id), CancellationToken.None)),
                Task.Run(() => Module.DecideAsync(Decide(id, DecisionOutcome.Decline, "Too risky."), CancellationToken.None)));

            results.Count(result => result.IsSuccess).Should().Be(1, "only one decision can leave Submitted");
            var loser = results.Single(result => !result.IsSuccess);
            loser.Error.Should().BeOfType<InvalidStateTransition>("a lost race is retried against the new state");
            var winner = results.Single(result => result.IsSuccess).Value;
            (await Module.GetAsync(id, CancellationToken.None))!.State.Should().Be(winner.State);
            (await PublishedAsync(id)).OfType<Published.ApplicationDecided>().Should().ContainSingle()
                .Which.Outcome.Should().Be(winner.Outcome);
            (await HistoryTypesAsync(id)).Should().HaveCount(2);
        }
    }

    [Fact]
    public async Task AcceptTerms_TwoDifferentCommandsRacing_PublishTheHandoffOnce()
    {
        for (var round = 0; round < 6; round++)
        {
            var id = await SubmitAndApproveAsync();

            var results = await Task.WhenAll(
                Task.Run(() => Module.AcceptTermsAsync(Accept(id, 1), CancellationToken.None)),
                Task.Run(() => Module.AcceptTermsAsync(Accept(id, 1), CancellationToken.None)));

            results.Count(result => result.IsSuccess).Should().Be(1);
            results.Single(result => !result.IsSuccess).Error.Should().BeOfType<InvalidStateTransition>();
            (await PublishedAsync(id)).OfType<Published.ApplicationAccepted>().Should().ContainSingle();
        }
    }

    [Fact]
    public async Task Commands_UnknownApplication_ReturnNotFoundAndStoreNothing()
    {
        var unknown = new LoanApplicationId(Guid.NewGuid());
        var decide = Approve(unknown);
        var accept = Accept(unknown, 1);
        var withdraw = Withdraw(unknown, "Not needed.");

        var decided = await Module.DecideAsync(decide, CancellationToken.None);
        var accepted = await Module.AcceptTermsAsync(accept, CancellationToken.None);
        var withdrawn = await Module.WithdrawAsync(withdraw, CancellationToken.None);

        decided.Error.Should().BeOfType<NotFound>().Which.Id.Should().Be(unknown.Value);
        accepted.Error.Should().BeOfType<NotFound>();
        withdrawn.Error.Should().BeOfType<NotFound>();
        (await ReceiptCountAsync(ReceiptHandler.DecideApplication, decide.CommandId)).Should().Be(0);
        (await ReceiptCountAsync(ReceiptHandler.AcceptTerms, accept.CommandId)).Should().Be(0);
        (await ReceiptCountAsync(ReceiptHandler.WithdrawApplication, withdraw.CommandId)).Should().Be(0);
        (await PublishedAsync(unknown)).Should().BeEmpty();
    }

    [Fact]
    public async Task AcceptTerms_BeforeApproval_IsRejectedWithoutAReceiptOrAnEvent()
    {
        var id = await SubmitAsync();
        var command = Accept(id, 1);

        var result = await Module.AcceptTermsAsync(command, CancellationToken.None);

        result.Error.Should().BeOfType<InvalidStateTransition>();
        (await ReceiptCountAsync(ReceiptHandler.AcceptTerms, command.CommandId)).Should().Be(0);
        (await PublishedAsync(id)).Should().ContainSingle().Which.Should().BeOfType<Published.ApplicationSubmitted>();
        (await HistoryTypesAsync(id)).Should().ContainSingle();
    }

    [Fact]
    public async Task AcceptTerms_RejectedCommandRepeatedAfterApproval_RunsAgainAndSucceeds()
    {
        var id = await SubmitAsync();
        var command = Accept(id, 1);
        (await Module.AcceptTermsAsync(command, CancellationToken.None)).IsSuccess.Should().BeFalse();
        (await Module.DecideAsync(Approve(id), CancellationToken.None)).IsSuccess.Should().BeTrue();

        var retried = await Module.AcceptTermsAsync(command, CancellationToken.None);

        retried.IsSuccess.Should().BeTrue("a rejection stores no receipt, so the same command is evaluated again");
    }

    [Fact]
    public async Task AcceptTerms_StaleTermsVersion_ReturnsStaleTermsVersionAndChangesNothing()
    {
        var id = await SubmitAndApproveAsync();

        var result = await Module.AcceptTermsAsync(Accept(id, termsVersion: 7), CancellationToken.None);

        result.Error.Should().Be(new StaleTermsVersion(Expected: 1, Actual: 7));
        (await Module.GetAsync(id, CancellationToken.None))!.State.Should().Be(LoanApplicationState.Approved);
        (await PublishedAsync(id)).OfType<Published.ApplicationAccepted>().Should().BeEmpty();
    }

    [Fact]
    public async Task Submit_InvalidApplication_ReturnsAValidationErrorAndStoresNothing()
    {
        var valid = NewSubmit();
        var command = valid with { Applicant = valid.Applicant with { CountryCode = "ZZ" } };

        var result = await Module.SubmitAsync(command, CancellationToken.None);

        result.Error.Should().BeOfType<ValidationError>().Which.Field.Should().Be("CountryCode");
        (await ReceiptCountAsync(ReceiptHandler.SubmitApplication, command.CommandId)).Should().Be(0);
        (await ListAsync(command.Product)).Should().BeEmpty();
    }

    [Fact]
    public async Task Decide_ApproveWithoutTerms_ReturnsAValidationErrorAndWritesNothing()
    {
        var id = await SubmitAsync();

        var result = await Module.DecideAsync(Decide(id, DecisionOutcome.Approve, "Looks fine."), CancellationToken.None);

        result.Error.Should().BeOfType<ValidationError>().Which.Field.Should().Be("FinalTerms");
        (await Module.GetAsync(id, CancellationToken.None))!.State.Should().Be(LoanApplicationState.Submitted);
        (await HistoryTypesAsync(id)).Should().ContainSingle();
    }

    [Fact]
    public async Task Commands_EmptyCommandId_AreRejectedAndStoreNothing()
    {
        // An empty id is the default of a Guid nobody set. Looked up as a receipt key, it would answer a second
        // submission with the first one's application id.
        var product = NewProduct();
        var first = NewSubmit(product) with { CommandId = Guid.Empty };
        var second = first with { Applicant = first.Applicant with { ApplicantId = Guid.NewGuid() } };
        var id = await SubmitAsync();

        var results = new[]
        {
            (await Module.SubmitAsync(first, CancellationToken.None)).Error,
            (await Module.SubmitAsync(second, CancellationToken.None)).Error,
            (await Module.DecideAsync(Approve(id) with { CommandId = Guid.Empty }, CancellationToken.None)).Error,
            (await Module.AcceptTermsAsync(Accept(id, 1) with { CommandId = Guid.Empty }, CancellationToken.None)).Error,
            (await Module.WithdrawAsync(Withdraw(id, "No longer needed.") with { CommandId = Guid.Empty }, CancellationToken.None)).Error,
        };

        results.Should().OnlyContain(error => error is ValidationError);
        results.Cast<ValidationError>().Should().OnlyContain(error => error.Field == "CommandId");
        (await ListAsync(product)).Should().BeEmpty();
        (await Module.GetAsync(id, CancellationToken.None))!.State.Should().Be(LoanApplicationState.Submitted);
        (await HistoryTypesAsync(id)).Should().ContainSingle();
    }

    [Fact]
    public async Task Get_UnknownApplication_ReturnsNull()
    {
        (await Module.GetAsync(new LoanApplicationId(Guid.NewGuid()), CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task List_FiltersByStateAndProduct_NewestFirst()
    {
        var product = NewProduct();
        var first = await SubmitAsync(product);
        var second = await SubmitAsync(product);
        var third = await SubmitAsync(product);
        (await Module.DecideAsync(Approve(second), CancellationToken.None)).IsSuccess.Should().BeTrue();
        (await Module.WithdrawAsync(Withdraw(third, "No longer needed."), CancellationToken.None)).IsSuccess.Should().BeTrue();

        var all = await ListAsync(product);
        var approved = await Module.ListAsync(
            new ApplicationListFilters([LoanApplicationState.Approved], product, null, null, Limit: 101, Offset: 0),
            CancellationToken.None);
        var none = await Module.ListAsync(
            new ApplicationListFilters([], product, null, null, Limit: 101, Offset: 0), CancellationToken.None);

        all.Select(view => view.Id).Should().BeEquivalentTo([first, second, third]);
        approved.IsSuccess.Should().BeTrue();
        none.IsSuccess.Should().BeTrue();
        approved.Value.Should().ContainSingle().Which.Id.Should().Be(second);
        none.Value.Should().BeEmpty();
    }

    [Theory]
    [InlineData(0, 0, "limit")]
    [InlineData(102, 0, "limit")]
    [InlineData(1, -1, "offset")]
    public async Task ListAsync_InvalidBounds_ReturnsValidationError(int limit, int offset, string field)
    {
        var filters = new ApplicationListFilters(null, null, null, null, Limit: limit, Offset: offset);
        var result = await Module.ListAsync(filters, CancellationToken.None);

        result.Error.Should().BeOfType<ValidationError>().Which.Field.Should().Be(field);
    }

    [Fact]
    public void AcceptedDisclosure_ReconstructedSnapshot_ComparesAllFieldsAndTheStoredFeeSequence()
    {
        // Equality inputs only, from AprcCalculatorTests.Calculate_ExactMidpoint_RoundsDisclosureUp
        // and the Level30E360_24m date fixture. This test computes no disclosure.
        var first = new ContractFee(nameof(ContractFee), null, Eur(50m));
        var second = first with { PaymentIndex = 1 };
        var fees = new List<ContractFee> { first, second };
        var snapshot = new AcceptedDisclosure(
            new Percentage(3.13m), Eur(1_074m), fees, new LocalDate(2026, 1, 15), new LocalDate(2026, 2, 15),
            "30E/360", PaymentFrequency.Monthly, "InterestOnlyBullet");
        var replay = snapshot with { Fees = [first with { }, second] };
        fees.Clear();

        snapshot.Fees.Should().Equal(first, second);
        replay.Should().Be(snapshot);
        replay.GetHashCode().Should().Be(snapshot.GetHashCode());
        (snapshot with { Fees = [second, first] }).Should().NotBe(snapshot);
        (snapshot with { Fees = [first with { Amount = Eur(0m) }, second] }).Should().NotBe(snapshot);
        (snapshot with { DisclosedAprc = Percentage.Zero }).Should().NotBe(snapshot);
        (snapshot with { TotalPayable = Eur(0m) }).Should().NotBe(snapshot);
        (snapshot with { AssumedDisbursementDate = snapshot.AssumedFirstPaymentDate }).Should().NotBe(snapshot);
        (snapshot with { AssumedFirstPaymentDate = snapshot.AssumedDisbursementDate }).Should().NotBe(snapshot);
        (snapshot with { DayCountConvention = "Act/360" }).Should().NotBe(snapshot);
        (snapshot with { Frequency = PaymentFrequency.Quarterly }).Should().NotBe(snapshot);
        (snapshot with { Repayment = "Annuity" }).Should().NotBe(snapshot);
    }

    private static SubmitApplication NewSubmit(ProductCode? product = null) =>
        SubmitCommand() with { CommandId = Guid.NewGuid(), Product = product ?? NewProduct() };

    private static DecideApplication Approve(LoanApplicationId id, DecidedTerms? terms = null) =>
        ApproveCommand(terms) with { CommandId = Guid.NewGuid(), Id = id };

    private static DecideApplication Decide(LoanApplicationId id, DecisionOutcome outcome, string rationale) =>
        DecideCommand(outcome, rationale) with { CommandId = Guid.NewGuid(), Id = id };

    private static AcceptTerms Accept(LoanApplicationId id, int termsVersion) =>
        AcceptCommand(termsVersion) with { CommandId = Guid.NewGuid(), Id = id };

    private static WithdrawApplication Withdraw(LoanApplicationId id, string reason) =>
        WithdrawCommand(reason) with { CommandId = Guid.NewGuid(), Id = id };

    private async Task<LoanApplicationId> SubmitAsync(ProductCode? product = null)
    {
        var result = await Module.SubmitAsync(NewSubmit(product), CancellationToken.None);
        result.IsSuccess.Should().BeTrue("the test setup must submit");
        return result.Value;
    }

    private async Task<LoanApplicationId> SubmitAndApproveAsync()
    {
        var id = await SubmitAsync();
        (await Module.DecideAsync(Approve(id), CancellationToken.None)).IsSuccess.Should().BeTrue("the test setup must approve");
        return id;
    }

    private async Task<IReadOnlyList<ApplicationView>> ListAsync(ProductCode product)
    {
        var filters = new ApplicationListFilters(null, product, null, null, Limit: 101, Offset: 0);
        var result = await Module.ListAsync(filters, CancellationToken.None);
        result.IsSuccess.Should().BeTrue();
        return result.Value;
    }

    private async Task<List<string>> HistoryTypesAsync(LoanApplicationId id)
    {
        await using var db = _fixture.CreateContext();
        return await db.LoanApplicationEvents.AsNoTracking()
            .Where(row => row.StreamId == id)
            .OrderBy(row => row.StreamVersion)
            .Select(row => row.Type)
            .ToListAsync();
    }

    private async Task<int> ReceiptCountAsync(string handler, Guid commandId)
    {
        await using var db = _fixture.CreateContext();
        return await db.Receipts(handler).AsNoTracking().CountAsync(receipt => receipt.CommandId == commandId);
    }

    // The outbox holds every test's events, so a row belongs to an application when its payload names the id.
    private async Task<List<IIntegrationEvent>> PublishedAsync(LoanApplicationId id)
    {
        var needle = $"%{id.Value}%";
        await using var db = _fixture.CreateContext();
        var rows = await db.Outbox.AsNoTracking()
            .Where(row => EF.Functions.Like(row.PayloadJson, needle))
            .ToListAsync();
        return rows
            .Select(row => IntegrationEventSerializer.Deserialize(row.Type, row.EventVersion, row.PayloadJson))
            .ToList();
    }
}
