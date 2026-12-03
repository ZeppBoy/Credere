using System.Globalization;
using System.Text.Json;
using Credere.Core.Results;
using Credere.Core.ValueObjects;
using Credere.Modules.Origination;
using Credere.Modules.Origination.Application.Commands.AcceptTerms;
using Credere.Modules.Origination.Application.Commands.DecideApplication;
using Credere.Modules.Origination.Application.Commands.SubmitApplication;
using Credere.Modules.Origination.Contracts;
using Credere.Modules.Origination.IntegrationEvents;
using Credere.Modules.Servicing;
using Credere.Modules.Servicing.Application.Commands.AccrueInterest;
using Credere.Modules.Servicing.Application.Commands.Activate;
using Credere.Modules.Servicing.Application.Commands.ApplyAging;
using Credere.Modules.Servicing.Application.Commands.Disburse;
using Credere.Modules.Servicing.Application.Commands.ExecutePayoff;
using Credere.Modules.Servicing.Application.Commands.RecordPayment;
using Credere.Modules.Servicing.Application.Queries.GetLoan;
using Credere.Modules.Servicing.Application.Queries.QuotePayoff;
using Credere.Modules.Servicing.Contracts;
using Credere.Shared.IntegrationEvents;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Xunit;

namespace Credere.Integration.Tests.M2;

[Collection(M2SqlServerTestGroup.Name)]
[Trait("Requires", "Docker")]
public sealed class LoanLifecycleTests(M2SqlServerFixture fixture)
{
    private static readonly string[] OriginationEventTypes = ["ApplicationSubmitted", "ApplicationDecided", "ApplicationAccepted"];
    private static readonly string[] ServicingEventTypes =
    [
        "LoanDisbursed", "LoanActivated", "LoanAged", "LoanAged",
        "PaymentRecorded", "PaymentRecorded", "PaymentRecorded", "LoanPaidOff",
    ];

    [Fact]
    public async Task AcceptedApplication_DeliveredTwiceAndCommandsRetried_ServicesOneLoanThroughPayoff()
    {
        var token = CancellationToken.None;
        var origin = fixture.Services.GetRequiredService<IOriginationModule>();
        var servicing = fixture.Services.GetRequiredService<IServicingModule>();
        var delivery = fixture.Services.GetRequiredService<IIntegrationEventHandler<ApplicationAccepted>>();
        var correlation = Guid.NewGuid();

        // Synthetic applicant from Origination's ApplicationSamples. Terms and business dates are from
        // M2-03's approved IA-14 vector (InterestAccrual/reference-vectors.md) and the M1 Level30E360_24m fixture.
        var applicant = new ApplicantSnapshot(
            Guid.NewGuid(), "Test Applicant", new LocalDate(1985, 6, 15), "DE", Eur(4200m), Eur(600m));
        var terms = new DecidedTerms(Eur(10_000m), new Percentage(5m), LoanTerm.FromMonths(24));
        var submit = new SubmitApplication(
            Guid.NewGuid(), applicant, ProductCode.Create(M2SqlServerFixture.Product).Value,
            new RequestedTerms(terms.Principal, terms.Term), correlation);
        var applicationId = Succeeded(await origin.SubmitAsync(submit, token));
        var submitted = await origin.GetAsync(applicationId, token);
        submitted!.State.Should().Be(LoanApplicationState.Submitted);

        var approve = new DecideApplication(
            Guid.NewGuid(), applicationId, DecisionOutcome.Approve, "Meets the underwriting rules.", terms, correlation);
        var approved = Succeeded(await origin.DecideAsync(approve, token));
        approved.State.Should().Be(LoanApplicationState.Approved);
        approved.TermsVersion.Should().Be(1);

        var accept = new AcceptTerms(Guid.NewGuid(), applicationId, approved.TermsVersion, correlation);
        Succeeded(await origin.AcceptTermsAsync(accept, token));
        var acceptedApplication = await origin.GetAsync(applicationId, token);
        acceptedApplication!.State.Should().Be(LoanApplicationState.AcceptedByBorrower);
        acceptedApplication.DecidedTerms.Should().Be(terms);

        var publisherOutbox = await fixture.ReadAsync<PersistedOutboxEvent>($"""
            SELECT Id, [Type] AS EventType, EventVersion, PayloadJson FROM origination.Outbox
            """, token);
        publisherOutbox.Select(row => row.EventType).Should().BeEquivalentTo(OriginationEventTypes);
        var accepted = publisherOutbox.Single(row => row.EventType == nameof(ApplicationAccepted)).ReadAcceptance();
        accepted.ApplicationId.Should().Be(applicationId);
        accepted.TermsVersion.Should().Be(approved.TermsVersion);
        accepted.AcceptedTerms.Should().Be(terms);
        accepted.Product.Should().Be(submit.Product);
        accepted.CorrelationId.Should().Be(correlation);
        accepted.AcceptedAt.Should().Be(M2SqlServerFixture.RecordedAt);

        // Delivery uses the event read after the publisher transaction committed.
        var source = applicationId.Value;
        (await fixture.ReadAsync<Guid>(
            $"SELECT Id AS Value FROM servicing.DisbursementIntents WHERE SourceReference = {source}", token)).Should().BeEmpty();
        await delivery.HandleAsync(accepted, token);
        var intentId = new DisbursementIntentId((await fixture.ReadAsync<Guid>(
            $"SELECT Id AS Value FROM servicing.DisbursementIntents WHERE SourceReference = {source}", token)).Should().ContainSingle().Which);
        var intent = await servicing.GetDisbursementIntentAsync(intentId, token);
        intent!.SourceReference.Should().Be(source);
        intent.AcceptedTermsVersion.Should().Be(accepted.TermsVersion);
        intent.Product.Should().Be(accepted.Product.Value);
        intent.Terms.Should().Be(new AcceptedLoanTerms(terms.Principal, terms.NominalRate, terms.Term));
        intent.State.Should().Be(DisbursementIntentState.Pending);
        intent.LoanId.Should().BeNull();

        var disburse = new Disburse(
            Guid.NewGuid(), intentId, new LocalDate(2026, 1, 15), new LocalDate(2026, 2, 15), correlation);
        var loanId = Succeeded(await servicing.DisburseAsync(disburse, token));
        var disbursed = await servicing.GetAsync(loanId, token);
        disbursed!.State.Should().Be(LoanState.Disbursed);
        disbursed.SourceReference.Should().Be(source);
        disbursed.TermsVersion.Should().Be(accepted.TermsVersion);
        disbursed.Principal.Should().Be(terms.Principal);
        disbursed.NominalRate.Should().Be(terms.NominalRate);
        disbursed.Term.Should().Be(terms.Term);
        var schedule = await servicing.GetScheduleAsync(loanId, token);
        schedule.Should().NotBeNull();
        schedule!.Rows.Should().HaveCount(terms.Term.Months);
        schedule.Rows[0].PaymentDate.Should().Be(disburse.FirstPaymentDate);
        schedule.Rows[0].InterestDue.Should().Be(Eur(41.67m));

        var activate = new Activate(Guid.NewGuid(), loanId, new LocalDate(2026, 1, 16), correlation);
        Succeeded(await servicing.ActivateAsync(activate, token));
        (await servicing.GetAsync(loanId, token))!.State.Should().Be(LoanState.Active);

        var late = new ApplyAging(Guid.NewGuid(), loanId, new LocalDate(2026, 2, 16), 1, correlation);
        var aged = Succeeded(await servicing.ApplyAgingAsync(late, token));
        aged.Should().Be(new AgingResult(LoanState.PastDue, 1, Changed: true));

        // IA-14 clears both interest balances and reduces the balance by EUR 1,000.
        var payFirst = new RecordPayment(Guid.NewGuid(), loanId, Eur(1043.06m), late.BusinessDate, correlation);
        var first = Succeeded(await servicing.RecordPaymentAsync(payFirst, token));
        first.Allocation.PastDueInterestAllocated.Should().Be(Eur(41.67m));
        first.Allocation.CurrentInterestAllocated.Should().Be(Eur(1.39m));
        first.Allocation.PrincipalAllocated.Should().Be(Eur(1000m));
        AssertBalances((await servicing.GetAsync(loanId, token))!, 9000m);

        var accrue = new AccrueInterest(Guid.NewGuid(), loanId, new LocalDate(2026, 2, 20), correlation);
        var accrued = Succeeded(await servicing.AccrueInterestAsync(accrue, token));
        accrued.Should().Be(new AccrualResult(accrue.BusinessDate, Eur(5m), Changed: true));
        var repeatDate = accrue with { CommandId = Guid.NewGuid() };
        Succeeded(await servicing.AccrueInterestAsync(repeatDate, token))
            .Should().Be(new AccrualResult(accrue.BusinessDate, Eur(0m), Changed: false));

        var paySecond = new RecordPayment(Guid.NewGuid(), loanId, accrued.Accrued, accrue.BusinessDate, correlation);
        var second = Succeeded(await servicing.RecordPaymentAsync(paySecond, token));
        second.Allocation.CurrentInterestAllocated.Should().Be(Eur(5m));
        second.Allocation.PrincipalAllocated.Should().Be(Eur(0m));
        AssertBalances((await servicing.GetAsync(loanId, token))!, 9000m);

        var cure = new ApplyAging(Guid.NewGuid(), loanId, accrue.BusinessDate, 0, correlation);
        var cured = Succeeded(await servicing.ApplyAgingAsync(cure, token));
        cured.Should().Be(new AgingResult(LoanState.Active, null, Changed: true));

        var quote = Succeeded(await servicing.QuotePayoffAsync(new QuotePayoff(loanId, accrue.BusinessDate), token));
        quote.Should().Be(new PayoffQuote(
            loanId, accrue.BusinessDate, Eur(9000m), Eur(0m), Eur(0m), Eur(0m), Eur(9000m)));
        var payOff = new ExecutePayoff(Guid.NewGuid(), loanId, quote.PayoffDate, quote.Total, correlation);
        var payoff = Succeeded(await servicing.ExecutePayoffAsync(payOff, token));
        payoff.Allocation.PrincipalAllocated.Should().Be(quote.Principal);
        payoff.Allocation.Excess.Should().Be(Eur(0m));
        var servicingOutbox = await ReadServicingOutboxAsync(token);
        AssertServicingOutbox(servicingOutbox, loanId, correlation, first.PaymentId, second.PaymentId, payoff.PaymentId);

        // Replay the publisher event and retry the original commands against the completed lifecycle.
        await delivery.HandleAsync(accepted, token);
        Succeeded(await origin.SubmitAsync(submit, token)).Should().Be(applicationId);
        Succeeded(await origin.DecideAsync(approve, token)).Should().Be(approved);
        Succeeded(await origin.AcceptTermsAsync(accept, token)).Should().Be(Unit.Value);
        Succeeded(await servicing.DisburseAsync(disburse, token)).Should().Be(loanId);
        Succeeded(await servicing.ActivateAsync(activate, token)).Should().Be(Unit.Value);
        Succeeded(await servicing.ApplyAgingAsync(late, token)).Should().Be(aged);
        Succeeded(await servicing.RecordPaymentAsync(payFirst, token)).Should().Be(first);
        Succeeded(await servicing.AccrueInterestAsync(accrue, token)).Should().Be(accrued);
        Succeeded(await servicing.RecordPaymentAsync(paySecond, token)).Should().Be(second);
        Succeeded(await servicing.ApplyAgingAsync(cure, token)).Should().Be(cured);
        Succeeded(await servicing.ExecutePayoffAsync(payOff, token)).Should().Be(payoff);

        (await origin.GetAsync(applicationId, token)).Should().Be(acceptedApplication);
        var closed = await servicing.GetAsync(loanId, token);
        closed!.State.Should().Be(LoanState.PaidOff);
        closed.AccruedThroughDate.Should().Be(quote.PayoffDate);
        AssertBalances(closed, 0m);
        (await servicing.GetScheduleAsync(loanId, token)).Should().Be(schedule);
        var disbursedIntent = await servicing.GetDisbursementIntentAsync(intentId, token);
        disbursedIntent.Should().Be(intent with { State = DisbursementIntentState.Disbursed, LoanId = loanId });

        await AssertHistoryAsync(applicationId.Value, loanId.Value, correlation,
            [
                ("ApplicationSubmitted", submit.CommandId), ("ApplicationApproved", approve.CommandId),
                ("ApplicationAccepted", accept.CommandId),
            ],
            [
                ("LoanDisbursed", disburse.CommandId), ("LoanActivated", activate.CommandId),
                ("LoanBecamePastDue", late.CommandId), ("InterestAccrued", payFirst.CommandId),
                ("PaymentReceived", payFirst.CommandId), ("InterestAccrued", accrue.CommandId),
                ("PaymentReceived", paySecond.CommandId), ("LoanBecameActive", cure.CommandId),
                ("PaymentReceived", payOff.CommandId), ("LoanPaidOff", payOff.CommandId),
            ], token);

        await AssertReceiptsAsync(
            [
                new("SubmitApplication", submit.CommandId), new("DecideApplication", approve.CommandId),
                new("AcceptTerms", accept.CommandId), new("RegisterDisbursementIntent", accepted.EventId),
                new("Disburse", disburse.CommandId), new("Activate", activate.CommandId),
                new("ApplyAging", late.CommandId), new("ApplyAging", cure.CommandId),
                new("RecordPayment", payFirst.CommandId), new("RecordPayment", paySecond.CommandId),
                new("AccrueInterest", accrue.CommandId), new("AccrueInterest", repeatDate.CommandId),
                new("ExecutePayoff", payOff.CommandId),
            ], token);

        (await fixture.ReadAsync<PersistedOutboxEvent>($"""
            SELECT Id, [Type] AS EventType, EventVersion, PayloadJson FROM origination.Outbox
            """, token)).Should().BeEquivalentTo(publisherOutbox);
        (await ReadServicingOutboxAsync(token)).Should().BeEquivalentTo(servicingOutbox);

        (await fixture.ReadAsync<Guid>($"SELECT Id AS Value FROM servicing.DisbursementIntents", token))
            .Should().Equal(intentId.Value);
        (await fixture.ReadAsync<Guid>($"SELECT Id AS Value FROM servicing.Loans", token)).Should().Equal(loanId.Value);
        await AssertLedgersAsync(loanId.Value,
            [
                new(payFirst.CommandId, 43.06m), new(accrue.CommandId, 5m),
            ],
            [
                new(first.PaymentId.Value, payFirst.CommandId, 1043.06m, 41.67m, 1.39m, 1000m),
                new(second.PaymentId.Value, paySecond.CommandId, 5m, 0m, 5m, 0m),
                new(payoff.PaymentId.Value, payOff.CommandId, 9000m, 0m, 0m, 9000m),
            ], token);
    }

    private async Task AssertHistoryAsync(
        Guid applicationId, Guid loanId, Guid correlation,
        (string EventType, Guid CommandId)[] expectedOrigination,
        (string EventType, Guid CommandId)[] expectedServicing,
        CancellationToken cancellationToken)
    {
        var applications = await fixture.ReadAsync<HistoryEntry>($"""
            SELECT StreamVersion, [Type] AS EventType, CommandId, CorrelationId
            FROM origination.LoanApplicationEvents WHERE StreamId = {applicationId} ORDER BY StreamVersion
            """, cancellationToken);
        applications.Should().Equal(expectedOrigination.Select((entry, index) =>
            new HistoryEntry(index + 1, entry.EventType, entry.CommandId, correlation)));

        var loans = await fixture.ReadAsync<HistoryEntry>($"""
            SELECT StreamVersion, [Type] AS EventType, CommandId, CorrelationId
            FROM servicing.LoanEvents WHERE StreamId = {loanId} ORDER BY StreamVersion
            """, cancellationToken);
        loans.Should().Equal(expectedServicing.Select((entry, index) =>
            new HistoryEntry(index + 1, entry.EventType, entry.CommandId, correlation)));
    }

    private async Task AssertReceiptsAsync(ReceiptEntry[] expected, CancellationToken cancellationToken)
    {
        var receipts = await fixture.ReadAsync<ReceiptEntry>($"""
            SELECT 'SubmitApplication' AS Handler, CommandId FROM origination.CommandReceipts_SubmitApplication
            UNION ALL SELECT 'DecideApplication', CommandId FROM origination.CommandReceipts_DecideApplication
            UNION ALL SELECT 'AcceptTerms', CommandId FROM origination.CommandReceipts_AcceptTerms
            UNION ALL SELECT 'RegisterDisbursementIntent', CommandId FROM servicing.CommandReceipts_RegisterDisbursementIntent
            UNION ALL SELECT 'Disburse', CommandId FROM servicing.CommandReceipts_Disburse
            UNION ALL SELECT 'Activate', CommandId FROM servicing.CommandReceipts_Activate
            UNION ALL SELECT 'ApplyAging', CommandId FROM servicing.CommandReceipts_ApplyAging
            UNION ALL SELECT 'RecordPayment', CommandId FROM servicing.CommandReceipts_RecordPayment
            UNION ALL SELECT 'AccrueInterest', CommandId FROM servicing.CommandReceipts_AccrueInterest
            UNION ALL SELECT 'ExecutePayoff', CommandId FROM servicing.CommandReceipts_ExecutePayoff
            """, cancellationToken);
        receipts.Should().BeEquivalentTo(expected);
    }

    private async Task AssertLedgersAsync(
        Guid loanId, AccrualPosting[] expectedAccruals, PaymentPosting[] expectedPayments, CancellationToken cancellationToken)
    {
        var accruals = await fixture.ReadAsync<StoredAccrual>($"""
            SELECT CommandId, Amount
            FROM servicing.AccrualLedger WHERE LoanId = {loanId}
            """, cancellationToken);
        accruals.Select(row => new AccrualPosting(row.CommandId, ParseAmount(row.Amount))).Should().BeEquivalentTo(expectedAccruals);

        var payments = await fixture.ReadAsync<StoredPayment>($"""
            SELECT PaymentId, CommandId, Amount, PastDueInterestAllocated, CurrentInterestAllocated, PrincipalAllocated
            FROM servicing.PaymentLedger WHERE LoanId = {loanId}
            """, cancellationToken);
        payments.Select(row => new PaymentPosting(
            row.PaymentId, row.CommandId, ParseAmount(row.Amount), ParseAmount(row.PastDueInterestAllocated),
            ParseAmount(row.CurrentInterestAllocated), ParseAmount(row.PrincipalAllocated))).Should().BeEquivalentTo(expectedPayments);
    }

    private Task<PersistedOutboxEvent[]> ReadServicingOutboxAsync(CancellationToken cancellationToken) =>
        fixture.ReadAsync<PersistedOutboxEvent>($"""
            SELECT Id, [Type] AS EventType, EventVersion, PayloadJson FROM servicing.Outbox
            """, cancellationToken);

    private static void AssertServicingOutbox(
        PersistedOutboxEvent[] events, LoanId loanId, Guid correlation,
        PaymentId firstPayment, PaymentId secondPayment, PaymentId payoff)
    {
        events.Select(row => row.EventType).Should().BeEquivalentTo(ServicingEventTypes);
        events.Select(row => row.Id).Should().OnlyHaveUniqueItems();
        var paymentIds = new List<Guid>();
        foreach (var row in events)
        {
            using var document = JsonDocument.Parse(row.PayloadJson);
            var payload = document.RootElement;
            row.EventVersion.Should().Be(1);
            payload.GetProperty("EventId").GetGuid().Should().Be(row.Id);
            payload.GetProperty("LoanId").GetGuid().Should().Be(loanId.Value);
            payload.GetProperty("CorrelationId").GetGuid().Should().Be(correlation);
            if (row.EventType == "PaymentRecorded")
            {
                paymentIds.Add(payload.GetProperty("PaymentId").GetGuid());
            }
            else if (row.EventType == "LoanPaidOff")
            {
                payload.GetProperty("FinalPaymentId").GetGuid().Should().Be(payoff.Value);
            }
        }

        paymentIds.Should().BeEquivalentTo(new[] { firstPayment.Value, secondPayment.Value, payoff.Value });
    }

    private static void AssertBalances(LoanView loan, decimal principal)
    {
        loan.RemainingPrincipal.Should().Be(Eur(principal));
        loan.PastDueInterest.Should().Be(Eur(0m));
        loan.CurrentInterest.Should().Be(Eur(0m));
        loan.FeesOutstanding.Should().Be(Eur(0m));
    }

    private static T Succeeded<T>(Result<T, DomainError> result)
    {
        result.IsSuccess.Should().BeTrue("the facade should succeed ({0})", result);
        return result.Value;
    }

    private static Money Eur(decimal amount) => Money.Create(amount, "EUR").Value;

    private static decimal ParseAmount(string amount) => decimal.Parse(amount, CultureInfo.InvariantCulture);

    private sealed record HistoryEntry(long StreamVersion, string EventType, Guid CommandId, Guid CorrelationId);

    private sealed record ReceiptEntry(string Handler, Guid CommandId);

    private sealed record AccrualPosting(Guid CommandId, decimal Amount);

    private sealed record PaymentPosting(
        Guid PaymentId, Guid CommandId, decimal Amount, decimal PastDueInterest, decimal CurrentInterest, decimal Principal);

    private sealed record StoredAccrual(Guid CommandId, string Amount);

    private sealed record StoredPayment(
        Guid PaymentId, Guid CommandId, string Amount,
        string PastDueInterestAllocated, string CurrentInterestAllocated, string PrincipalAllocated);
}
