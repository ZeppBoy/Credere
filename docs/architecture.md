# Architecture

Credere is a **modular monolith**. One deployable artifact. Strict bounded-context modules inside. Module boundaries are enforced at build time by `tests/Credere.ArchitectureTests/` using `NetArchTest`. A failing architecture test is a failing build.

## 1. System context (C4 — Level 1)

```
┌──────────────┐           ┌──────────────┐           ┌──────────────┐
│   Banker     │   HTTPS   │              │   stdio   │   Claude     │
│  (browser)   ├──────────▶│   Credere    │◀──────────┤   Desktop    │
└──────────────┘           │              │           └──────────────┘
                           │  monolith    │
┌──────────────┐           │              │           ┌──────────────┐
│   Scheduler  │  trigger  │              │   OTLP    │   Langfuse   │
│   (cron)     ├──────────▶│              ├──────────▶│   + Aspire   │
└──────────────┘           └──────┬───────┘           └──────────────┘
                                  │
                      ┌───────────┴───────────┐
                      ▼                       ▼
              ┌──────────────┐        ┌──────────────┐
              │ SQL Server   │        │  MongoDB     │
              │  (aggregates)│        │  (AI + blobs)│
              └──────────────┘        └──────────────┘
```

Three hosts share the monolith's binaries but run separately:

- **`Credere.Api`** — ASP.NET Core minimal-API host. Serves the banker UI and external callers.
- **`Credere.Batch`** — worker host. Runs the daily accrual + aging job and the outbox dispatcher.
- **`Credere.Mcp`** — MCP server (stdio in M5, HTTP in M6). Exposes read tools to Claude Desktop.

## 2. Module map (C4 — Level 2)

```
                     ┌───────────────────────────────────┐
                     │           Hosts (composition)     │
                     │  Credere.Api  Credere.Batch  Credere.Mcp
                     └──────────────────┬────────────────┘
                                        │ wires via IModule interfaces
                                        ▼
       ┌──────────────┬──────────────┬──────────────┬──────────────┬──────────────┐
       │ Origination  │   Servicing  │   Documents  │   Reporting  │      Ai      │
       │   module     │    module    │    module    │    module    │    module    │
       └──────┬───────┴──────┬───────┴──────┬───────┴──────┬───────┴──────┬───────┘
              │              │              │              │              │
              └──────────────┴──────┬───────┴──────────────┴──────────────┘
                                    │
                            ┌───────┴───────┐
                            │ Credere.Core  │   NodaTime-only kernel: value objects, math, Result
                            │ Credere.Shared│   Time-free event + command abstractions
                            └───────────────┘
```

### Modules

| Module | Bounded context | SQL schema | Public interface |
|---|---|---|---|
| **Origination** | LoanApplication aggregate, underwriting and [acceptance disclosure](modules/origination.md#accepted-inputs-for-documents) (planned for M3) | `origination` | `IOriginationModule` |
| **Servicing** | Loan aggregate, actual disbursement schedule, payment allocation, aging and payoff | `servicing` | `IServicingModule` |
| **Documents** | PDF generation; blob storage in Mongo; metadata in SQL | `documents` | `IDocumentsModule` |
| **Reporting** | Dashboard read models (pure event consumer) | `reporting` | `IReportingModule` |
| **Ai** | Agents, MCP tools, deterministic guardrails; Mongo artifact stores | `ai` | `IAiModule` |

[Credere.Core](domain/aprc.md) owns the APRC solver. In M3, Origination will store the disclosed APRC with the accepted terms version, and Documents will use that disclosure for the agreement ([ADR-0013](adr/0013-m3-documents-delivery.md#d5--preserve-the-input-at-the-business-event)).

## 3. Dependency rules

The following rules are tested in `tests/Credere.ArchitectureTests/`:

1. `Credere.Core` depends only on NodaTime.
2. `Credere.Shared` depends only on BCL.
3. A `Credere.Modules.*` project references at most `Credere.Core` + `Credere.Shared`.
4. A `Credere.Modules.X` project MUST NOT reference `Credere.Modules.Y` for any Y ≠ X.
5. Host projects (`Credere.Api`, `Credere.Batch`, `Credere.Mcp`) may reference module projects for DI composition but must consume them through `I<Module>Module`.
6. Tests may reference anything they test.

Breaking any of these fails `dotnet build`. The fix is never to disable the test; it is to redesign the dependency (usually via an integration event).

## 4. Internal layout of a module

Each module project is self-contained and organized by feature slice. This excerpt shows the M2 layout for Origination and Servicing. The [Servicing module doc](modules/servicing.md#feature-slices-m2-initial-set) lists all of its feature slices. [ADR-0012](adr/0012-module-contract-file-layout.md) records the file placement and amends ADR-0008.

```
Credere.Modules.Servicing/
├── IServicingModule.cs                     Public facade in the module namespace.
├── ServicingModule.cs                      DI entry point.
├── Contracts/                             Public types shared by slices.
│   ├── LoanId.cs
│   ├── LoanState.cs
│   └── PaymentAllocation.cs
├── Application/
│   ├── Commands/
│   │   ├── Disburse/
│   │   ├── RecordPayment/                  Command and result (public), handler and validator (internal).
│   │   └── ApplyAging/
│   └── Queries/
│       ├── GetLoan/
│       └── QuotePayoff/
├── Domain/
│   ├── Loan.cs                             Internal aggregate.
│   ├── Events/                             Internal domain events.
│   └── PaymentAllocationWaterfall.cs
├── Infrastructure/
│   ├── ServicingDbContext.cs               Uses schema "servicing".
│   ├── Migrations/
│   ├── LoanRepository.cs
│   └── OutboxBridge.cs
└── IntegrationEvents/                      Public publisher-owned event records.
    ├── LoanDisbursed.cs
    ├── PaymentRecorded.cs
    └── LoanAged.cs
```

The facade namespace remains `Credere.Modules.Servicing` or `Credere.Modules.Origination`. Place shared public IDs, states, value types, views and module errors in `Contracts/` under the owning module. A feature slice under `Application/` holds its own command or query, result or view, handler and validator. The slice exposes the request and response types used by the facade. Tests for a slice live in the corresponding module test project. Each module publishes integration events from `IntegrationEvents/`. For cross-module subscriptions, the host owns the handler and calls the subscriber's facade (§6). Later modules define their subscriber-owned inputs and update their planned handler layouts in their own contract tasks ([ADR-0011](adr/0011-m2-module-contracts.md)).

## 5. Persistence

### SQL Server (primary — one schema per module)

- Each module has its own `DbContext`, pointed at the same SQL Server instance but a distinct schema (`origination`, `servicing`, `documents`, `reporting`, `ai`).
- Each aggregate has a **current-state table** with `[Timestamp] byte[] RowVersion` for optimistic concurrency.
- Each aggregate has an **append-only history table** (`<Entity>Events`) written in the same transaction as the state write via `SaveChangesAsync`.
- Each module has its own **outbox table** written in the same transaction.
- Command idempotency: per-handler **receipt tables** keyed on `CommandId`.

See [`adr/0003-per-module-dbcontext-and-schema.md`](adr/0003-per-module-dbcontext-and-schema.md) and [`adr/0004-append-only-history.md`](adr/0004-append-only-history.md).

### MongoDB (secondary — AI artifacts + document blobs)

Collections:

| Collection | Purpose |
|---|---|
| `ai.agent_sessions` | One doc per agent invocation. Inputs, tool calls, final output, guardrail decisions, timings, cost, model version. |
| `ai.llm_calls` | Raw prompt / response pairs for post-hoc analysis. |
| `ai.eval_results` | Golden-dataset run outputs with judge scores, versioned by judge-prompt version. |
| `ai.eval_golden` | Golden datasets (mirrored as JSON lines under `docs/ai/golden/`). |
| `ai.agent_memory` | Optional per-agent scratchpad. |
| `documents.blobs` | Generated PDFs as binary with metadata (loan id, doc type, hash). |

The Documents module stores PDF metadata as a row in `documents.Documents` (SQL) and the blob bytes in `documents.blobs` (Mongo). Queries use SQL; blob retrieval uses Mongo. The transactional guarantee is: the SQL row is only committed if the Mongo write succeeds (two-phase pattern with compensation on failure — detailed in the Documents module doc).

## 6. Integration events — catalog

**Status:** Origination and Servicing events implemented in M2. Documents publication and three API-host subscriptions are planned for M3 under [ADR-0013](adr/0013-m3-documents-delivery.md). Reporting starts in M4 and Ai subscriptions follow later.

Events are `record` types defined in the publisher module's `IntegrationEvents/` folder, versioned with `[Version(n)]`. The payloads are in the publisher's module doc: [Origination](modules/origination.md#integration-events-published), [Servicing](modules/servicing.md#integration-events-published), [Documents](modules/documents.md), [Ai](modules/ai.md).

| Event | Publisher | Intended subscribers |
|---|---|---|
| `ApplicationSubmitted` | Origination | Ai (credit decisioning, optional), Reporting |
| `ApplicationDecided` | Origination | Reporting |
| `ApplicationAccepted` | Origination | Servicing (the handoff, see below), Reporting |
| `ApplicationWithdrawn` | Origination | Reporting |
| `LoanDisbursed` | Servicing | Documents (agreement PDF), Reporting |
| `LoanActivated` | Servicing | Reporting |
| `PaymentRecorded` | Servicing | Documents (receipt PDF), Reporting, Ai (early-warning signal source) |
| `PaymentExcessRecorded` | Servicing | Reporting |
| `LoanAged` | Servicing | Reporting, Ai (early-warning, collections) |
| `LoanPaidOff` | Servicing | Reporting |
| `LoanWrittenOff` | Servicing | Reporting |
| `LoanRestructured` | Servicing | Reporting |
| `LoanRecovered` | Servicing | Reporting |
| [`DocumentGenerated` v1](modules/documents.md#integration-events) | Documents | Reporting (M4) |
| `AgentRecommendationProduced` | Ai | Reporting |

`ApplicationDecided` used to list Servicing as a subscriber ("await disbursement"). It no longer does: a decision is not a handoff, because the borrower has not accepted the terms yet. Servicing starts from `ApplicationAccepted`.

Domain events (`PaymentReceived`, `InterestAccrued`, `LoanBecamePastDue` and the rest of the lifecycle events that are not integration events) are `internal` to their module and are not in this catalog.

### Crossing a module boundary

A module project references only `Credere.Core` and `Credere.Shared` (§3), so a subscriber cannot reference the publisher's event record. The host closes the gap (owner decision D4 of the M2 plan, [ADR-0011](adr/0011-m2-module-contracts.md)):

1. The subscriber module defines its own public input, a command on its facade, with an opaque source id and the data it needs.
2. A host-owned `IIntegrationEventHandler<TEvent>` references both modules, maps the publisher's event to the subscriber's input and calls the subscriber's facade. It uses the event's `EventId` as the command's `CommandId`, so a duplicate delivery is a receipt hit.
3. The mapping is transport translation, not business logic. It is tested against the real outbox payload.

M2 verified the [acceptance handoff](modules/servicing.md#handoff-from-origination) in the SQL Server integration test. For M3, `Credere.Api` registers these three adapters under `IntegrationEvents/` through `AddCredereEventDelivery`. Each passes through the original correlation id. The subscriber key is stable across process restarts and the move to Batch.

| Committed event | Subscriber key and command | Translation |
|---|---|---|
| Origination `ApplicationAccepted` v2 or upcast v1 | `Servicing.RegisterDisbursementIntent` | Map application id value, terms version, product value and accepted principal, nominal rate and term to the [intent command](modules/servicing.md#handoff-from-origination). Treasury confirmation remains a separate command. |
| Servicing `LoanDisbursed` v1 | `Documents.GenerateLoanAgreement` | Copy the loan id value and the [immutable agreement inputs](modules/documents.md#snapshot-ownership) for the source reference and accepted version. Supply both sets of terms for Documents to compare. Preserve the accepted disclosure regardless of actual dates. |
| Servicing `PaymentRecorded` v1 | `Documents.GenerateReceipt` | Copy loan and payment id values, effective date, amount, every allocation and resulting balance, excess and state. Neither `LoanPaidOff` nor `PaymentExcessRecorded` triggers another receipt. |

Schedule PDF generation is an explicit request. The host maps the original schedule from Servicing to `GenerateSchedule`. No event triggers that command. The separate vectors-first Origination task introduces [acceptance v2 and its v1 upcaster](modules/origination.md#accepted-inputs-for-documents). Both versions use one subscription and the same receipt key. Servicing events stay at v1. A future breaking change requires owner approval, a version bump, an upcaster and a publisher doc update.

## 7. Outbox and dispatch

### Committed reader planned for M3

Each publisher writes its own `Outbox` in the transaction with state, history and command receipt. The API reads through the publisher's single facade. Each reader is bound to one event type and subscriber key from §6. The caller cannot pass arbitrary table names, event names or subscriber keys. Modules keep SQL, serializers, entities, clocks and NodaTime mappings internal.

```csharp
// Credere.Shared.IntegrationEvents
public sealed record CommittedEvent<TEvent>(Guid EventId, TEvent? Payload)
    where TEvent : class, IIntegrationEvent;

public interface ICommittedOutboxReader<TEvent> where TEvent : class, IIntegrationEvent
{
    Task<IReadOnlyList<CommittedEvent<TEvent>>> ReadPendingAsync(
        Guid? afterEventId, int limit, CancellationToken cancellationToken);
    Task AcknowledgeAsync(Guid eventId, CancellationToken cancellationToken);
    Task RecordFailureAsync(Guid eventId, string errorCode, CancellationToken cancellationToken);
}
```

Start with a null cursor and a positive limit. Return at most the smaller of the limit and the configured page bound. Use committed isolation, filter on the bound type and exclude rows already acknowledged or still in backoff for this subscription. Order and seek by `Outbox.Id` using the same SQL Server ordering for both. Advance the cursor to the last returned id even if some rows failed. Retain it across bounded polling passes. Start a fresh sweep on an empty page or restart. Under continuous load interleave a fresh sweep at a configurable interval without discarding progress through older pages. An id or timestamp high-water mark cannot prove commit order. No business ordering is inferred from a page.

The publisher deserializes by stored type and `EventVersion`, applies approved upcasters and verifies the payload id equals the row id. A null payload represents an unreadable row, including an unsupported version or id mismatch. Call `RecordFailureAsync` with a fixed unreadable-event code, leave it unacknowledged and continue. No raw JSON or exception containing payload data crosses the boundary.

### Delivery and recovery

1. A hosted worker in `Credere.Api` polls on startup and at a configurable interval (default two seconds per [ADR-0005](adr/0005-transactional-outbox.md)). Bound each pass per subscription. Close the read scope before invoking the matching host handler. No publisher transaction spans a subscriber call.
2. The subscriber commits its effect with its per-handler command receipt. The handler identifies the subscriber and `CommandId = EventId` identifies the delivery. On a repeat, return the stored outcome. M2's intent receipt already provides this guarantee.
3. Only a successful result completes delivery. Because the Shared handler returns a plain task, translate a failed facade result into a failed delivery at the adapter boundary with a sanitized error code. Only a successfully completed task permits acknowledgement. After checking the source row and type, the publisher inserts or updates its unique `OutboxDeliveries` row keyed by `(SubscriberKey, EventId)`. The publisher sets `AcknowledgedAt` and clears the retry deadline. This acknowledgement is final and separate from the subscriber’s business receipt. Repeats succeed without another write.
4. Propagate cancellation without acknowledging. For a domain failure, unavailable snapshot or exception, isolate the failed event and call `RecordFailureAsync` with an allow-listed code. Never persist exception text or payloads. If recording fails, the event remains pending. A crash after subscriber commit and before acknowledgement redelivers the same command. A rolled-back publisher transaction offers no row.
5. M3 leaves global `DispatchedAt` untouched, including on success. Other event types and future subscribers remain eligible. In M4, transfer polling to `Credere.Batch` and disable the API worker at cutover. Reuse the subscriber keys, acknowledgements and receipts. The [general dispatcher](adr/0005-transactional-outbox.md) can mark global completion only after all required subscriptions succeed.

### Retry policy

The publisher verifies the source row and type on failure too. In one transaction, create or update the subscription row, increment `AttemptCount`, store the sanitized code in `LastError` and set `NextAttemptAt` from the injected clock. Ignore failures racing a completed acknowledgement. The first delay is one polling interval. Double the delay on consecutive failures, capped at five minutes under ADR-0005. Persist the deadline across restarts. A sweep skips the row until that deadline without delaying other events or subscribers.

Even a permanent mismatch stays pending until resolved. There is no attempt limit or silent discard. Log the first failure and changes of code per subscription and event, count repeated failures, and log recovery once. Test with a fake clock and persisted rows across restart, including an unreadable payload, the cap, a successful unrelated event and a late failure after acknowledgement.

### Paths for the M3 delivery tasks

The following order is proposed for [owner review on M3-C3](https://github.com/ZeppBoy/Credere/issues/123#issuecomment-7874155510). The coordinator must align dependencies and owned paths before work begins. Each writer rebases on the previous writer's merge. The path list below expands the named delivery entries in [the plan](plans/m3.md#contract-tasks).

1. **M3-C3** waits for M3-C1 and M3-C2. It defines `src/Credere.Shared/IntegrationEvents/{CommittedEvent,ICommittedOutboxReader}.cs` using only the BCL, plus the publisher snapshot and disclosure DTOs under `Contracts/`. It is the first writer of the Origination and Servicing facades. It lands the approved M3-C2 paged filters, `ListDisbursementIntentsAsync` and `GetLoanTimelineAsync` together with working implementations, registration, caller updates and tests. **M3-06** consumes those queries through the HTTP endpoints and does not edit the module facades.
2. **The separate vectors-first Origination task** follows M3-C3. It owns disclosure calculation, persistence and the switch to acceptance v2 with its upcaster. Agreement generation depends on it.
3. **M3-04** rebases after M3-C3 and the disclosure task have merged. It is the next writer of those facade interfaces and implementations. It adds the [Origination](modules/origination.md#accepted-inputs-for-documents) and [Servicing](modules/servicing.md#document-inputs) reader properties and the accepted agreement query with working implementations. It builds its migrations on the latest publisher snapshots.

**M3-04** owns the following additional paths for the facade members, scoped readers, immutable input projections, delivery acknowledgements and their generated migrations. Restrict changes to this delivery work. The API adapters and real SQL tests remain in the [issue's host paths](https://github.com/ZeppBoy/Credere/issues/128).

```text
src/Credere.Modules.Origination/{IOriginationModule,OriginationModule,Application/OriginationFacade}.cs
src/Credere.Modules.Servicing/{IServicingModule,ServicingModule,Application/ServicingModule}.cs
src/Credere.Modules.{Origination,Servicing}/Infrastructure/Delivery/**
src/Credere.Modules.Origination/Infrastructure/{OriginationDbContext,OriginationSchema}.cs
src/Credere.Modules.Servicing/Infrastructure/{ServicingDbContext,ServicingSchema}.cs
src/Credere.Modules.{Origination,Servicing}/Infrastructure/Migrations/**
```

## 8. Module public contracts

Each module exposes one facade interface. This excerpt shows three methods from the [Origination facade](modules/origination.md#facade); the full facades are in the module docs.

```csharp
public interface IOriginationModule
{
    Task<Result<LoanApplicationId, DomainError>> SubmitAsync(
        SubmitApplication command, CancellationToken cancellationToken);
    Task<Result<DecisionView, DomainError>> DecideAsync(
        DecideApplication command, CancellationToken cancellationToken);
    Task<ApplicationView?> GetAsync(LoanApplicationId id, CancellationToken cancellationToken);
}
```

- Public contracts include the facade, its command and query DTOs, views, strongly typed IDs, and integration events. See [ADR-0008](adr/0008-module-public-contracts.md).
- A command implements `Credere.Shared.Commands.ICommand` and carries a `CommandId`. An integration event implements `IIntegrationEvent`, carries `[Version(n)]`, and starts with its `EventId`. Both carry a `CorrelationId`.
- Facade methods are named `<Verb>Async`, take a `CancellationToken cancellationToken` last, and return `Result<T, DomainError>` for an operation that can fail for a business reason. A query for one aggregate returns a nullable view, and a missing aggregate in a `Result` method is `NotFound`.
- Every date a command depends on is an explicit `LocalDate` field. No handler or aggregate reads the clock for a business date; timestamps come from `IClock` in the handler.
- Facade operations return `Result<T, DomainError>` for expected business failures. `DomainError` and common errors live in `Credere.Core`. Module-specific errors extend `DomainError` in the owning module and are public when exposed through its facade. See [ADR-0009](adr/0009-result-and-domainerror-in-core.md).
- Aggregates, repositories, `DbContext`, domain events, and feature handlers are `internal`.

Hosts wire modules via extension methods:

```csharp
builder.Services
    .AddCredereCore(builder.Configuration)
    .AddOriginationModule(builder.Configuration)
    .AddServicingModule(builder.Configuration)
    .AddDocumentsModule(builder.Configuration)
    .AddReportingModule(builder.Configuration)
    .AddAiModule(builder.Configuration);
```

### HTTP surface and authentication (Planned, M3)

`Credere.Api` is the only HTTP entry for `web/`. The wire contract is [`api.md`](api.md); the decisions are in [ADR-0014](adr/0014-m3-api-auth.md).

- Each endpoint maps transport input to one facade command or query and maps the `Result` back through the central mapper of [ADR-0006](adr/0006-error-semantics.md). No business logic lives in the host.
- M3 adds three host composition methods under `Credere.Api/Composition/`, called once from `Program.cs`: `AddCredereAuthentication` (JWT bearer validation, scope policies and, in development only, the OpenIddict issuer), `MapCredereEndpoints`, and `AddCredereEventDelivery` (ADR-0013, M3-C1).
- Authentication is configuration: a development issuer inside the API, or an external authority. Either way the API validates standard OIDC bearer tokens with audience `credere-api`, and each action requires its own scope.
- The issuer's state lives in a host-owned `identity` schema, not in a module. No module references it.
- The OpenAPI description is generated from the API, committed as `docs/openapi/credere-api.json`, and the TypeScript types in `web/lib/generated/` are generated from it. Both are regenerated, never hand-edited.

## 9. Cross-cutting concerns

- **Observability:** OpenTelemetry is configured in the host. Every module's `DbContext` is instrumented; every agent / MCP call produces a span.
- **Auth:** JWT bearer with scopes (`banker:read`, `banker:simulate`, `banker:write`). Validated in the API host and in the MCP host.
- **Config:** typed options per module (`OriginationOptions`, `ServicingOptions`, etc.). Bound from `appsettings.json` + `user-secrets`.

## 10. Testing strategy

| Scope | Project | Tooling |
|---|---|---|
| Unit | `Credere.Core.Tests`, `Credere.Shared.Tests` | xUnit, FluentAssertions, FsCheck.Xunit |
| Mutation | `Credere.Core.Tests` | Stryker.NET ≥80% |
| Per-module | `Credere.Modules.*.Tests` | xUnit, Testcontainers (SQL Server + Mongo as needed) |
| End-to-end composition | `Credere.Integration.Tests` | WebApplicationFactory + Testcontainers |
| Architecture | `Credere.ArchitectureTests` | NetArchTest — enforces every rule in §3 |
| AI evaluation | `Credere.Ai.Evals` (console) + `Credere.Modules.Ai.Tests` | Hand-rolled harness, LLM-as-judge |

Running `dotnet test` from the repo root runs every scope except AI evaluations (which cost money and run via a separate `credere-evals` entry point).
