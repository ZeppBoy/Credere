# Module — Origination

**Project:** `src/Credere.Modules.Origination/`
**Schema:** `origination`
**Public contract:** `IOriginationModule`
**Status:** Public contracts, the aggregate, and SQL Server persistence are Implemented (M2). Facade wiring is Planned (M2-07). The module contract is recorded in [ADR-0011](../adr/0011-m2-module-contracts.md).

## Bounded context

The Origination module owns the pre-disbursement life of a loan application. An application represents the borrower's request plus the lender's response (approve / decline / request more info). The module is complete the moment an application is either declined or accepted by the borrower and handed off; it does **not** own the servicing loan.

## Aggregates

### `LoanApplication` (internal)

```csharp
internal sealed class LoanApplication
{
    public LoanApplicationId Id { get; }
    public ApplicantSnapshot Applicant { get; }
    public ProductCode Product { get; }
    public RequestedTerms Terms { get; }
    public int TermsVersion { get; private set; }            // 0 until the first approval; +1 for every approval.
    public DecidedTerms? DecidedTerms { get; private set; }  // Set by an approval.
    public LoanApplicationState State { get; private set; }
    public UnderwritingDecision? Decision { get; private set; }
    public IReadOnlyList<LoanApplicationEvent> UncommittedEvents { get; }

    internal static Result<LoanApplication, DomainError> Submit(SubmitApplication cmd, LoanApplicationId id, Instant now);
    internal Result<Unit, DomainError> Decide(DecideApplication cmd, Instant now);
    internal Result<Unit, DomainError> AcceptTerms(AcceptTerms cmd, Instant now);
    internal Result<Unit, DomainError> Withdraw(WithdrawApplication cmd, Instant now);
}
```

The aggregate never reads the clock: the handler takes `IClock` from DI and passes the `Instant`.

### States and transitions

- `Submitted` — applicant has submitted; underwriting not yet completed.
- `UnderReview` — a human review was requested; underwriting continues.
- `Approved` — underwriting approved; awaiting borrower acceptance of the decided terms.
- `AcceptedByBorrower` — decided terms accepted; the handoff event has been published. Terminal for this module.
- `Declined` — terminal.
- `Withdrawn` — terminal.

| From | Command | Guard | To | Domain event | Integration event |
|---|---|---|---|---|---|
| (none) | Submit | the command validates | Submitted | `ApplicationSubmitted` | `ApplicationSubmitted` |
| Submitted / UnderReview | Decide | `Outcome` is `Approve`; `FinalTerms` present | Approved (`TermsVersion` + 1) | `ApplicationApproved` | `ApplicationDecided` |
| Submitted / UnderReview | Decide | `Outcome` is `Decline`; `FinalTerms` absent | Declined | `ApplicationDeclined` | `ApplicationDecided` |
| Submitted | Decide | `Outcome` is `HumanReview`; `FinalTerms` absent | UnderReview | `ApplicationSentToReview` | `ApplicationDecided` |
| Approved | AcceptTerms | `TermsVersion` equals the current version | AcceptedByBorrower | `ApplicationAccepted` | `ApplicationAccepted` |
| Submitted / UnderReview / Approved | Withdraw | reason non-empty | Withdrawn | `ApplicationWithdrawn` | `ApplicationWithdrawn` |

Any other `(state, command)` pair returns `InvalidStateTransition`, with the state and command names as strings. A declined or withdrawn application rejects every command. An `AcceptTerms` carrying a version other than the current one returns `StaleTermsVersion`, so a borrower never accepts terms an underwriter has since replaced. An accepted application cannot be withdrawn: the handoff is already under way.

## Public contract

All public types live in the `Credere.Modules.Origination` assembly. Commands implement `Credere.Shared.Commands.ICommand`; events implement `IIntegrationEvent` and carry `[Version(1)]`.

```csharp
public readonly record struct LoanApplicationId(Guid Value);

public enum LoanApplicationState { Submitted, UnderReview, Approved, AcceptedByBorrower, Declined, Withdrawn }
public enum DecisionOutcome { Approve, Decline, HumanReview }

public sealed record ProductCode
{
    public string Value { get; }
    public static Result<ProductCode, DomainError> Create(string value);   // 1-32 characters of A-Z, 0-9, '-' and '_'.
}

public sealed record ApplicantSnapshot(
    Guid ApplicantId,
    string FullName,
    LocalDate DateOfBirth,
    string CountryCode,            // ISO 3166-1 alpha-2.
    Money MonthlyIncome,
    Money MonthlyDebtPayments);

public sealed record RequestedTerms(Money Principal, LoanTerm Term);

public sealed record DecidedTerms(Money Principal, Percentage NominalRate, LoanTerm Term);
```

`ApplicantSnapshot` carries personal data. It stays out of logs and source (AGENTS.md §10). The fields are the ones the credit-decisioning rules read: country, income and debt payments for the DTI rule ([agents.md](../ai/agents.md)). The repayment type, payment frequency, day count and aging thresholds are product attributes configured in Servicing ([servicing.md](servicing.md#product-configuration)), so the application's terms hold only the amount, rate and term.

### Facade

```csharp
public interface IOriginationModule
{
    Task<Result<LoanApplicationId, DomainError>> SubmitAsync(
        SubmitApplication command, CancellationToken cancellationToken);
    Task<Result<DecisionView, DomainError>> DecideAsync(
        DecideApplication command, CancellationToken cancellationToken);
    Task<Result<Unit, DomainError>> AcceptTermsAsync(
        AcceptTerms command, CancellationToken cancellationToken);
    Task<Result<Unit, DomainError>> WithdrawAsync(
        WithdrawApplication command, CancellationToken cancellationToken);

    Task<ApplicationView?> GetAsync(LoanApplicationId id, CancellationToken cancellationToken);
    Task<IReadOnlyList<ApplicationView>> ListAsync(
        ApplicationListFilters filters, CancellationToken cancellationToken);
}
```

All commands carry a `CommandId` for idempotency. A missing application returns `NotFound` from a `Result` method and `null` from a query. [ADR-0007](../adr/0007-command-idempotency.md)

The approved command execution policy is Planned (M2-07). The facade stores receipts for successful outcomes and re-evaluates a rejected command when the caller retries with the same ID. Before returning a rejection, the handler checks the receipt again so a concurrent duplicate can return the winning outcome. A concurrency conflict triggers another attempt in a fresh scope, up to three attempts total. If all three attempts conflict, the facade returns `ConcurrencyConflict`.

### Commands, queries and views

```csharp
public sealed record SubmitApplication(
    Guid CommandId,
    ApplicantSnapshot Applicant,
    ProductCode Product,
    RequestedTerms Terms,
    Guid CorrelationId) : ICommand;

public sealed record DecideApplication(
    Guid CommandId,
    LoanApplicationId Id,
    DecisionOutcome Outcome,
    string Rationale,
    DecidedTerms? FinalTerms,        // Required for Approve; absent for Decline and HumanReview.
    Guid CorrelationId) : ICommand;

public sealed record AcceptTerms(
    Guid CommandId, LoanApplicationId Id, int TermsVersion, Guid CorrelationId) : ICommand;

public sealed record WithdrawApplication(
    Guid CommandId, LoanApplicationId Id, string Reason, Guid CorrelationId) : ICommand;

public sealed record ApplicationListFilters(
    IReadOnlyList<LoanApplicationState>? States,
    ProductCode? Product,
    Instant? SubmittedAfter,
    Instant? SubmittedBefore);

public sealed record DecisionView(
    LoanApplicationId Id,
    DecisionOutcome Outcome,
    string Rationale,
    DecidedTerms? FinalTerms,
    int TermsVersion,
    LoanApplicationState State);

public sealed record ApplicationView(
    LoanApplicationId Id,
    ApplicantSnapshot Applicant,
    ProductCode Product,
    RequestedTerms RequestedTerms,
    DecidedTerms? DecidedTerms,
    int TermsVersion,
    LoanApplicationState State,
    DecisionOutcome? LastOutcome,
    string? LastRationale,
    Instant SubmittedAt);
```

The planned handlers use the existing domain validation. It returns `ValidationError` for invalid input such as an `Approve` without `FinalTerms`, a `Decline` with them, an empty `Rationale` or `Reason`, a non-positive principal, a `NominalRate` above 100%, or an unknown country code. The command records have no invariants of their own.

### Errors

Origination returns the common errors of [ADR-0006](../adr/0006-error-semantics.md) (`ValidationError`, `NotFound`, `InvalidStateTransition`, `ConcurrencyConflict`, `ConflictingTerms`) and one module error, public because the facade returns it:

```csharp
public sealed record StaleTermsVersion(int Expected, int Actual)
    : DomainError("stale-terms-version", "The terms were replaced after the version the borrower saw.");
```

## Integration events published

Events live in `src/Credere.Modules.Origination/IntegrationEvents/`. Every event has `Guid EventId` first (the outbox row id) and `Guid CorrelationId` last. Event timestamps come from the handler's `IClock`.

```csharp
[Version(1)] public sealed record ApplicationSubmitted(
    Guid EventId, LoanApplicationId ApplicationId, ApplicantSnapshot Applicant, ProductCode Product,
    RequestedTerms Terms, Instant SubmittedAt, Guid CorrelationId) : IIntegrationEvent;

[Version(1)] public sealed record ApplicationDecided(
    Guid EventId, LoanApplicationId ApplicationId, DecisionOutcome Outcome, string Rationale,
    DecidedTerms? FinalTerms, int? TermsVersion, Instant DecidedAt, Guid CorrelationId) : IIntegrationEvent;

[Version(1)] public sealed record ApplicationAccepted(
    Guid EventId, LoanApplicationId ApplicationId, ProductCode Product, int TermsVersion,
    DecidedTerms AcceptedTerms, Instant AcceptedAt, Guid CorrelationId) : IIntegrationEvent;

[Version(1)] public sealed record ApplicationWithdrawn(
    Guid EventId, LoanApplicationId ApplicationId, string Reason, Instant WithdrawnAt,
    Guid CorrelationId) : IIntegrationEvent;
```

| Event | When | Intended subscribers |
|---|---|---|
| `ApplicationSubmitted` | `SubmitAsync` succeeds | Ai (credit decisioning, optional), Reporting |
| `ApplicationDecided` | `DecideAsync` succeeds, for any outcome | Reporting |
| `ApplicationAccepted` | `AcceptTermsAsync` succeeds | Servicing (the handoff, through the host: [servicing.md](servicing.md#handoff-from-origination)), Reporting |
| `ApplicationWithdrawn` | `WithdrawAsync` succeeds | Reporting |

`ApplicationDecided` is no longer the handoff event. Servicing starts from `ApplicationAccepted`, so a disbursement never begins from an approval the borrower has not accepted.

### Accepted inputs for Documents

**Planned (M3).** Keep `ApplicationAccepted` v1 unchanged. The [committed reader](../architecture.md#7-outbox-and-dispatch) and the following projection belong to `IOriginationModule`. The projection is a private delivery input for the host. It is never an additional public integration event or an HTTP application lookup.

```csharp
// Contracts/AcceptedPartySnapshot.cs
public sealed record AcceptedPartySnapshot(
    LoanApplicationId ApplicationId, int TermsVersion, Instant AcceptedAt,
    ProductCode Product, DecidedTerms AcceptedTerms, string BorrowerName);

// IOriginationModule
ICommittedOutboxReader<ApplicationAccepted> AcceptedApplications { get; }
Task<Result<AcceptedPartySnapshot, DomainError>> GetAcceptedPartyAsync(
    LoanApplicationId id, int termsVersion, CancellationToken cancellationToken);
```

Build the projection from the committed acceptance and the immutable applicant name supplied at submission, keyed by application and accepted version. Read the original history within Origination. Expose only the name from the applicant snapshot. Never include income, debt, birth date or the decision rationale. Return `NotFound` for absent acceptance and `StaleTermsVersion` for a different version. Never substitute current applicant details.

The host uses `ApplicationAccepted` alone for [intent registration](servicing.md#handoff-from-origination). For a later disbursement it uses `SourceReference` as the application id value and requires the exact version. [Disclosure provenance](documents.md#snapshot-ownership) remains open on #121. M2's `DecidedTerms` contains no disclosed APRC.

## Integration events consumed

None in M2. The module may subscribe to `AgentRecommendationProduced` in M6 to attach AI credit recommendations to an application (handled by a cross-cutting observer rather than inside Origination's domain).

## Persistence — `origination` schema

`OriginationDbContext` owns the SQL Server schema. Its generated `InitialOrigination` migration creates the module tables. EF Core records migrations in `origination.__EFMigrationsHistory`.

| Table | Key and purpose |
|---|---|
| `LoanApplications` | `Id` identifies a current-state row. `StreamVersion` records the applied event position and SQL Server manages `RowVersion` for optimistic concurrency. |
| `LoanApplicationEvents` | `Id` identifies a history row. `(StreamId, StreamVersion)` is unique, and `StreamId` references `LoanApplications.Id`. |
| `Outbox` | `Id` is the integration event ID. A filtered index on `OccurredAt` covers rows where `DispatchedAt` is null. |
| `CommandReceipts_SubmitApplication` | `CommandId` is the primary key. The row stores `ReceivedAt` and `OutcomeJson`. |
| `CommandReceipts_DecideApplication` | Same receipt layout. |
| `CommandReceipts_AcceptTerms` | Same receipt layout. |
| `CommandReceipts_WithdrawApplication` | Same receipt layout. |

History and outbox rows store the event type, `EventVersion` and JSON payload. The repository stages the state, append-only history, integration events and command receipt explicitly and saves them in one transaction. A stale row version or a unique-key conflict returns `ConcurrencyConflict`. [ADR-0004](../adr/0004-append-only-history.md) · [ADR-0005](../adr/0005-transactional-outbox.md)

Command loading restores the aggregate from the tracked state row and carries its row version into the update. The audit and rebuild path replays the untracked history through the stream version observed on the state row. It checks event sequence, payload version and stream identity.

Amounts and nominal rates are stored as exact invariant decimal text in `varchar(32)`. This preserves the values accepted by the domain. Numeric sorting and aggregation in SQL would require a conversion with an explicit supported range and scale. Instants are UTC `datetime2(7)` values at 100 ns precision. Dates of birth use SQL `date`, with non-ISO dates converted to the equivalent ISO day. The converters live in the module's `Infrastructure/`. [Persistence converter decision](../open-questions.md#8-where-do-shared-persistence-converters-live)

The persistence reader lists applications newest first, then by application ID. A null state filter matches all states and an empty one matches none. `SubmittedAfter` is inclusive and `SubmittedBefore` is exclusive. Results return as one unpaged list.

## Invariants

- An approved application has final `DecidedTerms`, and `TermsVersion` is at least 1.
- Terms version is monotonically increasing; a previously-accepted terms version cannot be modified, because an accepted application accepts no further command.
- `ApplicationAccepted` is published exactly once per application, and only from `Approved`. Servicing therefore sees an application only after the borrower has accepted it.
- A declined or withdrawn application is terminal and rejects every subsequent command.

## Feature slices (M2 initial set)

```
Credere.Modules.Origination/Application/Commands/
├── SubmitApplication/
├── DecideApplication/
├── AcceptTerms/
└── WithdrawApplication/

Credere.Modules.Origination/Application/Queries/
├── GetApplication/
└── ListApplications/
```

The planned slices use concrete internal handlers and the existing domain validation. Each slice has a command or query contract, a result or view type, and tests.

## Open items

See [`../open-questions.md`](../open-questions.md) #1 for how Ai reads this module's data.
