using System.Globalization;
using System.Text.Json;
using Credere.Core.Results;
using Credere.Core.Schedules;
using Credere.Core.ValueObjects;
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
using Credere.Modules.Servicing.Application.Queries.ListDisbursementIntents;
using Credere.Modules.Servicing.Application.Queries.ListLoans;
using Credere.Modules.Servicing.Application.Queries.QuotePayoff;
using Credere.Modules.Servicing.Contracts;
using Credere.Modules.Servicing.Infrastructure;
using Credere.Modules.Servicing.Infrastructure.Serialization;
using Credere.Modules.Servicing.Tests.Infrastructure;
using Credere.Shared.IntegrationEvents;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using NodaTime.Text;
using Xunit;
using static Credere.Modules.Servicing.Tests.Domain.AccrualSamples;
using static Credere.Modules.Servicing.Tests.Domain.Loans.LoanSamples;
using static Credere.Modules.Servicing.Tests.Infrastructure.PersistenceSamples;
using Published = Credere.Modules.Servicing.IntegrationEvents;

namespace Credere.Modules.Servicing.Tests.Application;

[Collection(SqlServerTestGroup.Name)]
[Trait("Requires", "Docker")]
public sealed class ServicingModuleTests(SqlServerFixture fixture)
{
    private static CancellationToken TestToken => CancellationToken.None;

    [Theory]
    [InlineData(0, 0, "limit")]
    [InlineData(102, 0, "limit")]
    [InlineData(1, -1, "offset")]
    public async Task PagedQueries_InvalidBounds_ReturnValidationErrorBeforeLookup(int limit, int offset, string field)
    {
        await using var provider = CreateProvider(NewProduct());
        var module = provider.GetRequiredService<IServicingModule>();
        var loans = await module.ListAsync(
            new LoanListFilters(null, null, null, null, Limit: limit, Offset: offset), TestToken);
        var intents = await module.ListDisbursementIntentsAsync(
            new DisbursementIntentFilters(null, null, Limit: limit, Offset: offset), TestToken);
        var timeline = await module.GetLoanTimelineAsync(NewLoanId(), limit, offset, TestToken);

        loans.Error.Should().BeOfType<ValidationError>().Which.Field.Should().Be(field);
        intents.Error.Should().BeOfType<ValidationError>().Which.Field.Should().Be(field);
        timeline.Error.Should().BeOfType<ValidationError>().Which.Field.Should().Be(field);
    }

    [Fact]
    public async Task GetLoanTimelineAsync_MissingLoan_ReturnsNotFound()
    {
        await using var provider = CreateProvider(NewProduct());
        var module = provider.GetRequiredService<IServicingModule>();
        var id = NewLoanId();
        var result = await module.GetLoanTimelineAsync(id, 101, 0, TestToken);

        result.Error.Should().Be(new NotFound("Loan", id.Value));
    }

    [Fact]
    public async Task RegisterDisbursementIntentAsync_ConcurrentDeliveryAndRepeatedTerms_KeepOneIntent()
    {
        var command = Registration();
        await using var services = CreateProvider(command.Product);
        var module = services.GetRequiredService<IServicingModule>();

        var deliveries = await Task.WhenAll(
            module.RegisterDisbursementIntentAsync(command, TestToken),
            module.RegisterDisbursementIntentAsync(command, TestToken));
        var registered = Succeeded(deliveries[0]);
        Succeeded(deliveries[1]).Should().Be(registered);

        var duplicateTerms = command with { CommandId = Guid.NewGuid() };
        Succeeded(await module.RegisterDisbursementIntentAsync(duplicateTerms, TestToken)).Should().Be(registered);

        var differentTerms = command with
        {
            CommandId = Guid.NewGuid(),
            Terms = command.Terms with { NominalRate = Percentage.Zero },
        };
        var conflict = await module.RegisterDisbursementIntentAsync(differentTerms, TestToken);
        conflict.Error.Should().BeOfType<ConflictingTerms>();
        (await module.RegisterDisbursementIntentAsync(differentTerms, TestToken)).Should().Be(conflict);

        await using var db = fixture.CreateContext();
        (await db.DisbursementIntents.CountAsync(row => row.SourceReference == command.SourceReference, TestToken))
            .Should().Be(1);
        (await db.Receipts(ReceiptHandler.RegisterDisbursementIntent)
            .CountAsync(row => row.CommandId == command.CommandId, TestToken)).Should().Be(1);
        (await module.GetDisbursementIntentAsync(registered.Id, TestToken)).Should().Be(registered);
    }

    [Theory]
    [InlineData(RepaymentType.Annuity, PaymentFrequency.Quarterly)]
    [InlineData(RepaymentType.Differentiated, PaymentFrequency.Monthly)]
    [InlineData(RepaymentType.InterestOnlyBullet, PaymentFrequency.Monthly)]
    public async Task DisburseAsync_AcceptedTermsAndProduct_ProduceOneLoanAndSchedule(
        RepaymentType repayment, PaymentFrequency frequency)
    {
        var registration = Registration();
        await using var provider = CreateProvider(registration.Product, repayment, frequency);
        var module = provider.GetRequiredService<IServicingModule>();
        var intent = Succeeded(await module.RegisterDisbursementIntentAsync(registration, TestToken));
        var command = new Disburse(Guid.NewGuid(), intent.Id, DisbursedOn, FirstDueDate, registration.CorrelationId);

        var secondCommand = command with { CommandId = Guid.NewGuid() };
        var confirmations = await Task.WhenAll(
            module.DisburseAsync(command, TestToken), module.DisburseAsync(secondCommand, TestToken));
        var id = confirmations.Should().ContainSingle(result => result.IsSuccess).Which.Value;
        confirmations.Should().ContainSingle(result => !result.IsSuccess).Which.Error.Should().BeOfType<InvalidStateTransition>();
        (await module.DisburseAsync(command, TestToken)).Should().Be(confirmations[0]);
        (await module.DisburseAsync(secondCommand, TestToken)).Should().Be(confirmations[1]);

        var loan = await module.GetAsync(id, TestToken);
        loan.Should().NotBeNull();
        loan!.State.Should().Be(LoanState.Disbursed);
        loan.Principal.Should().Be(registration.Terms.Principal);
        loan.NominalRate.Should().Be(registration.Terms.NominalRate);
        loan.TermsVersion.Should().Be(registration.AcceptedTermsVersion);
        loan.Frequency.Should().Be(frequency);
        loan.Repayment.Should().Be(repayment);

        var filters = new DisbursementIntentFilters(
            DisbursementIntentState.Disbursed, registration.SourceReference, Limit: 101, Offset: 0);
        Succeeded(await module.ListDisbursementIntentsAsync(filters, TestToken))
            .Should().ContainSingle().Which.LoanId.Should().Be(id);
        Succeeded(await module.ListDisbursementIntentsAsync(filters with { State = DisbursementIntentState.Pending }, TestToken))
            .Should().BeEmpty();
        Succeeded(await module.GetLoanTimelineAsync(id, 101, 0, TestToken))
            .Should().ContainSingle().Which.EventType.Should().Be("LoanDisbursed");
        Succeeded(await module.GetLoanTimelineAsync(id, 1, 1, TestToken)).Should().BeEmpty();

        var schedule = await module.GetScheduleAsync(id, TestToken);
        schedule!.Rows[0].PaymentDate.Should().Be(FirstDueDate);
        (await module.GetDisbursementIntentAsync(intent.Id, TestToken))!.LoanId.Should().Be(id);
        var loans = new LoanListFilters(
            [LoanState.Disbursed], registration.Product, DisbursedOn, DisbursedOn, Limit: 101, Offset: 0);
        Succeeded(await module.ListAsync(loans, TestToken)).Should().ContainSingle().Which.Should().Be(loan);
        var noStates = new LoanListFilters([], registration.Product, null, null, Limit: 101, Offset: 0);
        Succeeded(await module.ListAsync(noStates, TestToken)).Should().BeEmpty();

        (await PublishedAsync(registration.CorrelationId, TestToken)).Should().ContainSingle().Which
            .Should().BeOfType<Published.LoanDisbursed>().Which.AcceptedTermsVersion
            .Should().Be(registration.AcceptedTermsVersion);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DisburseAsync_NonIsoDate_RejectsBeforeCreatingSchedule(bool disbursementDate)
    {
        var registration = Registration();
        await using var provider = CreateProvider(registration.Product);
        var module = provider.GetRequiredService<IServicingModule>();
        var intent = Succeeded(await module.RegisterDisbursementIntentAsync(registration, TestToken));
        var foreignDisbursement = DisbursedOn.WithCalendar(CalendarSystem.Julian);
        var foreignFirstPayment = FirstDueDate.WithCalendar(CalendarSystem.Julian);
        var command = new Disburse(
            Guid.NewGuid(), intent.Id, disbursementDate ? foreignDisbursement : DisbursedOn,
            disbursementDate ? FirstDueDate : foreignFirstPayment, registration.CorrelationId);

        var result = await module.DisburseAsync(command, TestToken);
        result.Error.Should().BeOfType<ValidationError>().Which.Field
            .Should().Be(disbursementDate ? "disbursementDate" : "firstPaymentDate");
        (await module.DisburseAsync(command, TestToken)).Should().Be(result);

        (await module.GetDisbursementIntentAsync(intent.Id, TestToken))!.State.Should().Be(DisbursementIntentState.Pending);
        var filters = new LoanListFilters(null, registration.Product, null, null, Limit: 101, Offset: 0);
        Succeeded(await module.ListAsync(filters, TestToken)).Should().BeEmpty();
        (await PublishedAsync(registration.CorrelationId, TestToken)).Should().BeEmpty();
    }

    [Fact]
    public async Task DisburseAsync_ProductConfiguredAfterRejection_RetriesWithTheSameCommandId()
    {
        var registration = Registration();
        await using var initialProvider = CreateProvider(NewProduct());
        var initialModule = initialProvider.GetRequiredService<IServicingModule>();
        var intent = Succeeded(await initialModule.RegisterDisbursementIntentAsync(registration, TestToken));
        var command = new Disburse(Guid.NewGuid(), intent.Id, DisbursedOn, FirstDueDate, registration.CorrelationId);

        var rejected = await initialModule.DisburseAsync(command, TestToken);
        rejected.Error.Should().BeOfType<ValidationError>().Which.Field.Should().Be("product");
        (await initialModule.GetDisbursementIntentAsync(intent.Id, TestToken))!.State.Should().Be(DisbursementIntentState.Pending);
        (await PublishedAsync(registration.CorrelationId, TestToken)).Should().BeEmpty();
        await using var db = fixture.CreateContext();
        (await db.Receipts(ReceiptHandler.Disburse).AnyAsync(row => row.CommandId == command.CommandId, TestToken))
            .Should().BeFalse();

        await using var configuredProvider = CreateProvider(registration.Product);
        var configuredModule = configuredProvider.GetRequiredService<IServicingModule>();
        var id = Succeeded(await configuredModule.DisburseAsync(command, TestToken));
        Succeeded(await configuredModule.DisburseAsync(command, TestToken)).Should().Be(id);
        (await configuredModule.GetDisbursementIntentAsync(intent.Id, TestToken))!.LoanId.Should().Be(id);
        (await PublishedAsync(registration.CorrelationId, TestToken)).Should().ContainSingle().Which
            .Should().BeOfType<Published.LoanDisbursed>().Which.LoanId.Should().Be(id);
    }

    [Fact]
    public async Task ActivateAsync_ConfiguredHoliday_UsesTheFirstBusinessDayAfterIt()
    {
        var registration = Registration();
        await using var provider = CreateProvider(registration.Product, holiday: ActivatedOn);
        var module = provider.GetRequiredService<IServicingModule>();
        var id = await DisburseAsync(module, registration, TestToken);
        var onHoliday = new Activate(Guid.NewGuid(), id, ActivatedOn, registration.CorrelationId);
        (await module.ActivateAsync(onHoliday, TestToken)).Error.Should().BeOfType<ValidationError>();

        var nextBusinessDay = ActivatedOn.Next(IsoDayOfWeek.Monday);
        var activation = onHoliday with { EffectiveDate = nextBusinessDay, CommandId = Guid.NewGuid() };
        Succeeded(await module.ActivateAsync(activation, TestToken)).Should().Be(Unit.Value);
        Succeeded(await module.ActivateAsync(activation, TestToken)).Should().Be(Unit.Value);
        (await PublishedAsync(registration.CorrelationId, TestToken)).OfType<Published.LoanActivated>()
            .Should().ContainSingle().Which.EffectiveDate.Should().Be(nextBusinessDay);
    }

    [Fact]
    public async Task AccrueInterestAsync_ConcurrentCommandsForOneDate_PostOneLedgerRow()
    {
        var registration = Registration();
        await using var provider = CreateProvider(registration.Product);
        var module = provider.GetRequiredService<IServicingModule>();
        var id = await ActivateAsync(module, registration, TestToken);
        var command = new AccrueInterest(Guid.NewGuid(), id, FirstDueDate, registration.CorrelationId);
        var other = command with { CommandId = Guid.NewGuid() };

        var results = await Task.WhenAll(
            module.AccrueInterestAsync(command, TestToken), module.AccrueInterestAsync(other, TestToken));
        results.Select(Succeeded).Should().ContainSingle(result => result.Changed);
        Succeeded(await module.AccrueInterestAsync(command, TestToken)).Should().Be(results[0].Value);
        Succeeded(await module.AccrueInterestAsync(other, TestToken)).Should().Be(results[1].Value);

        await using var db = fixture.CreateContext();
        (await db.AccrualLedger.CountAsync(row => row.LoanId == id && row.BusinessDate == FirstDueDate, TestToken))
            .Should().Be(1);
        (await PublishedAsync(registration.CorrelationId, TestToken)).Should().HaveCount(2);
    }

    [Fact]
    public async Task RecordPaymentAsync_ConcurrentRetriesAndStalePayoff_PreservePaymentIdsAndEmitOnce()
    {
        var registration = Registration();
        await using var provider = CreateProvider(registration.Product);
        var module = provider.GetRequiredService<IServicingModule>();
        var id = await ActivateAsync(module, registration, TestToken);
        var payoffDate = Date("2026-02-16");
        var quote = new QuotePayoff(id, payoffDate);
        var original = Succeeded(await module.QuotePayoffAsync(quote, TestToken));

        // M2-03 interest accrual vector IA-14 uses this payment on the same date after accrual.
        var command = new RecordPayment(Guid.NewGuid(), id, Euro(1043.06m), payoffDate, registration.CorrelationId);
        var retries = await Task.WhenAll(
            module.RecordPaymentAsync(command, TestToken), module.RecordPaymentAsync(command, TestToken));
        var payment = Succeeded(retries[0]);
        Succeeded(retries[1]).Should().Be(payment);

        var stale = new ExecutePayoff(Guid.NewGuid(), id, payoffDate, original.Total, registration.CorrelationId);
        var rejected = await module.ExecutePayoffAsync(stale, TestToken);
        rejected.Error.Should().BeOfType<PayoffQuoteStale>();
        (await module.ExecutePayoffAsync(stale, TestToken)).Should().Be(rejected);

        var updated = Succeeded(await module.QuotePayoffAsync(quote, TestToken));
        var payoff = stale with { CommandId = Guid.NewGuid(), QuotedTotal = updated.Total };
        var settled = Succeeded(await module.ExecutePayoffAsync(payoff, TestToken));
        Succeeded(await module.ExecutePayoffAsync(payoff, TestToken)).Should().Be(settled);
        (await module.GetAsync(id, TestToken))!.State.Should().Be(LoanState.PaidOff);
        (await module.GetScheduleAsync(id, TestToken)).Should().Be(Schedule);

        var events = await PublishedAsync(registration.CorrelationId, TestToken);
        events.OfType<Published.PaymentRecorded>().Select(recorded => recorded.PaymentId)
            .Should().BeEquivalentTo(new[] { payment.PaymentId, settled.PaymentId });
        events.OfType<Published.LoanPaidOff>().Should().ContainSingle().Which.FinalPaymentId.Should().Be(settled.PaymentId);

        await using var db = fixture.CreateContext();
        (await db.PaymentLedger.CountAsync(row => row.LoanId == id, TestToken)).Should().Be(2);
    }

    [Fact]
    public async Task RecordPaymentAsync_Overpayment_EmitsOneExcessEvent()
    {
        var registration = Registration();
        await using var provider = CreateProvider(registration.Product);
        var module = provider.GetRequiredService<IServicingModule>();
        var id = await ActivateAsync(module, registration, TestToken);
        var quote = Succeeded(await module.QuotePayoffAsync(new QuotePayoff(id, FirstDueDate), TestToken));
        var command = new RecordPayment(
            Guid.NewGuid(), id, quote.Total + Euro(1m), FirstDueDate, registration.CorrelationId);
        var payment = Succeeded(await module.RecordPaymentAsync(command, TestToken));
        Succeeded(await module.RecordPaymentAsync(command, TestToken)).Should().Be(payment);
        (await PublishedAsync(registration.CorrelationId, TestToken)).OfType<Published.PaymentExcessRecorded>()
            .Should().ContainSingle().Which.PaymentId.Should().Be(payment.PaymentId);
    }

    [Theory]
    [InlineData(LoanState.WrittenOff)]
    [InlineData(LoanState.Restructured)]
    [InlineData(LoanState.Recovered)]
    public async Task ApplyAgingAsync_ChangesAndTerminalOutcome_EmitOnlyActualChanges(LoanState state)
    {
        var registration = Registration();
        await using var provider = CreateProvider(registration.Product);
        var module = provider.GetRequiredService<IServicingModule>();
        var id = await ActivateAsync(module, registration, TestToken);
        var aging = new ApplyAging(Guid.NewGuid(), id, FirstDueDate, 0, registration.CorrelationId);
        Succeeded(await module.ApplyAgingAsync(aging, TestToken)).Changed.Should().BeFalse();
        Succeeded(await module.ApplyAgingAsync(aging, TestToken)).Changed.Should().BeFalse();
        var defaulted = aging with { CommandId = Guid.NewGuid(), DaysPastDue = DefaultThreshold };
        Succeeded(await module.ApplyAgingAsync(defaulted, TestToken)).State.Should().Be(LoanState.Defaulted);

        var terminalCommandId = Guid.NewGuid();
        Task<Result<Unit, DomainError>> ApplyTerminalAsync() => state switch
        {
            LoanState.WrittenOff => module.WriteOffAsync(
                new WriteOff(terminalCommandId, id, FirstDueDate, WriteOffAt(FirstDueDate).Reason, registration.CorrelationId), TestToken),
            LoanState.Restructured => module.RestructureAsync(
                new Restructure(terminalCommandId, id, FirstDueDate, RestructureAt(FirstDueDate).Plan, registration.CorrelationId), TestToken),
            LoanState.Recovered => module.RecoverAsync(
                new Recover(terminalCommandId, id, FirstDueDate, RecoverAt(FirstDueDate).Method,
                    RecoverAt(FirstDueDate).RecoveredAmount, registration.CorrelationId), TestToken),
            _ => throw new ArgumentOutOfRangeException(nameof(state)),
        };

        Succeeded(await ApplyTerminalAsync()).Should().Be(Unit.Value);
        Succeeded(await ApplyTerminalAsync()).Should().Be(Unit.Value);

        (await module.GetAsync(id, TestToken))!.State.Should().Be(state);
        var events = await PublishedAsync(registration.CorrelationId, TestToken);
        events.OfType<Published.LoanAged>().Should().ContainSingle().Which.NewState.Should().Be(LoanState.Defaulted);
        events.Select(@event => @event.GetType().Name).Should().ContainSingle(name => name == $"Loan{state}");
    }

    [Fact]
    public async Task QuotePayoffAsync_MissingLoan_ReturnsNotFound()
    {
        await using var provider = CreateProvider(NewProduct());
        var module = provider.GetRequiredService<IServicingModule>();
        var unknown = NewLoanId();
        (await module.QuotePayoffAsync(new QuotePayoff(unknown, FirstDueDate), TestToken)).Error
            .Should().BeOfType<NotFound>().Which.Id.Should().Be(unknown.Value);
        (await module.GetAsync(unknown, TestToken)).Should().BeNull();
        (await module.GetScheduleAsync(unknown, TestToken)).Should().BeNull();
    }

    [Fact]
    public async Task AccrueInterestAsync_MissingLoan_ReturnsNotFoundWithoutAReceipt()
    {
        await using var provider = CreateProvider(NewProduct());
        var module = provider.GetRequiredService<IServicingModule>();
        var loanId = NewLoanId();
        var command = new AccrueInterest(Guid.NewGuid(), loanId, FirstDueDate, Guid.NewGuid());

        var result = await module.AccrueInterestAsync(command, TestToken);
        result.Error.Should().BeOfType<NotFound>().Which.Id.Should().Be(loanId.Value);

        await using var db = fixture.CreateContext();
        (await db.Receipts(ReceiptHandler.AccrueInterest).AnyAsync(row => row.CommandId == command.CommandId, TestToken))
            .Should().BeFalse();
    }

    [Fact]
    public async Task GetDisbursementIntentAsync_UnknownId_ReturnsNull()
    {
        await using var provider = CreateProvider(NewProduct());
        var module = provider.GetRequiredService<IServicingModule>();

        (await module.GetDisbursementIntentAsync(NewIntentId(), TestToken)).Should().BeNull();
    }

    private ServiceProvider CreateProvider(
        string product, RepaymentType repayment = RepaymentType.InterestOnlyBullet,
        PaymentFrequency frequency = PaymentFrequency.Monthly, LocalDate? holiday = null)
    {
        const string calendar = "Servicing:Calendars:weekdays";
        var prefix = $"Servicing:Products:{product}";
        var settings = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ConnectionStrings:SqlServer"] = fixture.ConnectionString,
            [$"{prefix}:DayCountConvention"] = Rate.DayCountConvention.Name,
            [$"{prefix}:Frequency"] = frequency.ToString(),
            [$"{prefix}:Repayment"] = repayment.ToString(),
            [$"{prefix}:PastDueThreshold"] = PastDueThreshold.ToString(CultureInfo.InvariantCulture),
            [$"{prefix}:DefaultThreshold"] = DefaultThreshold.ToString(CultureInfo.InvariantCulture),
            [$"{prefix}:Calendar"] = "weekdays",
            [$"{calendar}:NonBusinessWeekdays:0"] = nameof(IsoDayOfWeek.Saturday),
            [$"{calendar}:NonBusinessWeekdays:1"] = nameof(IsoDayOfWeek.Sunday),
        };
        if (holiday is { } date)
        {
            settings[$"{calendar}:Holidays:0"] = LocalDatePattern.Iso.Format(date);
        }

        return new ServiceCollection()
            .AddSingleton<IClock>(new FakeClock(Instant.FromUtc(2026, 11, 27, 8, 15, 30)))
            .AddServicingModule(new TestConfiguration(settings))
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    private async Task<IReadOnlyList<IIntegrationEvent>> PublishedAsync(Guid correlationId, CancellationToken cancellationToken)
    {
        await using var db = fixture.CreateContext();
        var rows = await db.Outbox.AsNoTracking().ToListAsync(cancellationToken);
        var events = new List<IIntegrationEvent>();
        foreach (var row in rows)
        {
            using var payload = JsonDocument.Parse(row.PayloadJson);
            if (payload.RootElement.GetProperty("CorrelationId").GetGuid() == correlationId)
            {
                events.Add(IntegrationEventSerializer.Deserialize(row.Type, row.EventVersion, row.PayloadJson));
            }
        }

        return events;
    }

    private static RegisterDisbursementIntent Registration() =>
        new(Guid.NewGuid(), Guid.NewGuid(), 1, NewProduct(), SampleTerms(), Guid.NewGuid());

    private static async Task<LoanId> DisburseAsync(
        IServicingModule module, RegisterDisbursementIntent command, CancellationToken cancellationToken)
    {
        var intent = Succeeded(await module.RegisterDisbursementIntentAsync(command, cancellationToken));
        return Succeeded(await module.DisburseAsync(
            new Disburse(Guid.NewGuid(), intent.Id, DisbursedOn, FirstDueDate, command.CorrelationId), cancellationToken));
    }

    private static async Task<LoanId> ActivateAsync(
        IServicingModule module, RegisterDisbursementIntent command, CancellationToken cancellationToken)
    {
        var id = await DisburseAsync(module, command, cancellationToken);
        _ = Succeeded(await module.ActivateAsync(
            new Activate(Guid.NewGuid(), id, ActivatedOn, command.CorrelationId), cancellationToken));
        return id;
    }
}
