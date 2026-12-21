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
    Guid CommandId, LoanApplicationId Id, int TermsVersion,
    LocalDate AssumedDisbursementDate,   // Entered by the operator. The host rejects a missing or malformed value
                                         // before it builds the command, because default(LocalDate) is a real date.
    Guid CorrelationId) : ICommand;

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

**Status:** Planned (M3). [D5](https://github.com/ZeppBoy/Credere/issues/121#issuecomment-7778298609) assigns the disclosure to Origination at acceptance. The calculation, its reference cases and persistence belong to a separate vectors-first task. M3-C1 specifies the contract only.

#### Acceptance and publication

1. Check the command receipt and validate the approved state and the requested terms version. Use that version's `DecidedTerms` and product. The borrower and HTTP client supply neither calculated values nor cash flows. The only date they supply is the assumed disbursement date.
2. Freeze the disclosure inputs from the sources the owner approved on [#143](https://github.com/ZeppBoy/Credere/issues/143#issuecomment-7913565882):
   - **Assumed disbursement date.** The explicit `AssumedDisbursementDate` of the command, entered by the operator. It is not configuration. Persist it with the disclosure.
   - **First payment date.** Derived by Origination from the assumed disbursement date by the product rule: one period after disbursement, with Credere's [D4 month-end convention](../domain/aprc.md#time-intervals). It is neither configuration nor manual input, and it is persisted with the disclosure.
   - **Product conventions** (interest day count, payment frequency, repayment method and the contractual fee list, which is explicitly empty when there are no fees). Origination-owned configuration keyed by product code and accepted terms version.
   - **Creditor details, jurisdiction and template id.** Versioned host configuration. The creditor is a fictitious demo bank. Jurisdiction and template follow the decision on [#125](https://github.com/ZeppBoy/Credere/issues/125).

   Never query Servicing, and derive no disclosure input from the clock. The injected `IClock` supplies audit timestamps only: `AcceptedAt`, the history row, the outbox row and the receipt time.
3. Origination prepares Core's `AprcRequest` with the single net drawdown and dated borrower payments including applicable charges. Call `IAprcCalculator.Calculate` and retain `AprcResult.Disclosed` in percent units. Calculate the total amount payable under the separately verified rules. The interest day count describes the assumed schedule. Core owns the [APRC time basis](../domain/aprc.md#time-intervals).
4. Commit the disclosure keyed by `(ApplicationId, TermsVersion)` with the accepted state, history, receipt and one outbox row. Pin the creditor, jurisdiction and template version in the private snapshot. Retries that find a receipt and history replays reuse the committed values without recalculation.

**Failed acceptance.** A missing or malformed assumed disbursement date never reaches the module: the host rejects it at the transport edge ([api.md](../api.md#applications-origination)). Missing configured inputs for the approved version or a calculation rejected by Core return `ValidationError` on `disclosure` with a sanitized reason, through the existing `Result<Unit, DomainError>`. [ADR-0006](../adr/0006-error-semantics.md) maps this to HTTP 400. Configuration errors and storage failures remain operational exceptions. Recheck the receipt before returning a rejection in case a concurrent duplicate succeeded.

A disclosure validation failure leaves the application in `Approved` at the same version and writes no disclosure, history, receipt or event. Retrying the same `CommandId` checks the receipt first. Without one, reload the current state and repeat the state and version checks before recalculating. Test a failure followed by corrected inputs and a successful retry, then replay that success and verify a single publication.

Approved v2 payload under [ADR-0013](../adr/0013-m3-documents-delivery.md): the owner approved `ApplicationAccepted` v2 with the v1 upcaster on [#138](https://github.com/ZeppBoy/Credere/pull/138#issuecomment-7874556206). The implementation is pending on [#143](https://github.com/ZeppBoy/Credere/issues/143). Keep the three-field `DecidedTerms` and `ApplicationDecided` v1 unchanged. Extend only the accepted version by placing `Disclosure` beside `AcceptedTerms`. This separates the underwriting input from the acceptance result.

```csharp
public sealed record ContractFee(string Code, int? PaymentIndex, Money Amount);

public sealed record AcceptedDisclosure(
    Percentage DisclosedAprc, Money TotalPayable, IReadOnlyList<ContractFee> Fees,
    LocalDate AssumedDisbursementDate, LocalDate AssumedFirstPaymentDate,
    string DayCountConvention, PaymentFrequency Frequency, string Repayment);

[Version(2)] public sealed record ApplicationAccepted(
    Guid EventId, LoanApplicationId ApplicationId, ProductCode Product, int TermsVersion,
    DecidedTerms AcceptedTerms, AcceptedDisclosure? Disclosure,
    Instant AcceptedAt, Guid CorrelationId) : IIntegrationEvent;
```

A fee identifies the contracted charge and its amount at drawdown (`PaymentIndex` absent) or at a scheduled payment (its row index). Freeze the collection by value. An explicit empty collection means no fees. An unknown fee schedule is missing input. This shape gives no authority to introduce a fee, choose charge treatment or select a date convention.

The publisher reads the original v1 shape above by stored version. Its upcaster preserves every field, including all ids and `AcceptedAt`, and sets `Disclosure` to null only for v1. New v2 writes require a complete disclosure. A v2 row with no disclosure is invalid. Never rewrite old rows, emit both versions for one command or compute historical values with today's settings. Apply the same distinction on history replay. The [intent mapping](servicing.md#handoff-from-origination) consumes the common fields of either version. Keep applicant and template data off the acceptance event.

#### Host projection

Expose the [committed reader](../architecture.md#7-outbox-and-dispatch) and a version-specific query on `IOriginationModule`. Only the host delivery adapter uses the projection. It is neither an integration event nor an HTTP resource.

```csharp
// Contracts/AcceptedAgreementSnapshot.cs
public sealed record AcceptedAgreementSnapshot(
    LoanApplicationId ApplicationId, int TermsVersion, Instant AcceptedAt,
    ProductCode Product, DecidedTerms AcceptedTerms, AcceptedDisclosure Disclosure,
    string BorrowerName, string CreditorName, string Jurisdiction, string TemplateVersion);

// IOriginationModule
ICommittedOutboxReader<ApplicationAccepted> AcceptedApplications { get; }
Task<Result<AcceptedAgreementSnapshot, DomainError>> GetAcceptedAgreementAsync(
    LoanApplicationId id, int termsVersion, CancellationToken cancellationToken);
```

On `LoanDisbursed`, the host maps `SourceReference` and `AcceptedTermsVersion` to the lookup key. Read the committed acceptance, its disclosure and the immutable name from submission. Exclude income, debt, birth date and rationale. Return `StaleTermsVersion` for a different version and `NotFound` for absent acceptance or missing disclosure, including legacy v1 without a snapshot. Leave [agreement delivery](documents.md#snapshot-ownership) pending in either case.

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
