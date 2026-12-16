# Status

**Last reviewed:** 2026-12-16 (M2 close-out)

Statuses:
- **Planned** — in the roadmap, not implemented.
- **Implemented** — code exists and compiles.
- **Verified** — automated tests pass.
- **Reviewed** — human review recorded (financial changes require this).

## M1 — Core math + shared primitives

| Area | Status |
|---|---|
| `Credere.Core` project skeleton | Implemented |
| `Credere.Shared` project skeleton | Implemented |
| `Result<T, E>`, `Unit`, `DomainError` hierarchy ([ADR-0009](adr/0009-result-and-domainerror-in-core.md)) | Verified |
| Value objects (Money, Percentage, LoanTerm) | Verified |
| Day-count conventions (Act/360, Act/365 Fixed, Act/Act ISDA, 30/360 ISDA, 30E/360) | Verified |
| `IInterestCalculator`, `FixedRate`, `FloatingRate`, `TieredRate` | Verified |
| `EffectiveRate` | Planned (deferred out of M1, [open question #10](open-questions.md)) |
| Schedule generators (annuity, differentiated, bullet) | Verified |
| APRC calculator (`EuCcdAnnexIII`, solver, `AprcCalculator`) | Verified |
| Integration-event and command abstractions in `Credere.Shared` | Verified |
| Outbox and receipt rows, idempotency receipts | Verified in [M2 module infrastructure](#m2--origination--servicing-modules) |
| Coverage (`coverlet.collector`) and mutation (Stryker.NET) tooling | Implemented |
| `Credere.Core` quality gates, measured on `f2afc82` (2026-11-25) | Core line coverage 98.92% (target ≥90%), Shared line coverage 100% (≥90%), Core mutation score 89.47% (≥80%). The APRC files score 87.12% against the plan's 85% target (#62, closed by #79). |

## M2 — Origination + Servicing modules

All eight [roadmap criteria](roadmap.md#m2--origination--servicing-modules) passed on [`db75cdf`](https://github.com/ZeppBoy/Credere/commit/db75cdf56ee82716d4eaf406923ec232afe54f21). The solution built with zero warnings, all 1,556 tests passed with none skipped, and formatting was clean.

### Acceptance evidence

| Criterion | Evidence |
|---|---|
| Facades and contracts | Verified the [versioned event contracts](https://github.com/ZeppBoy/Credere/pull/84) and the commands and queries exposed by [Origination](https://github.com/ZeppBoy/Credere/pull/111) and [Servicing](https://github.com/ZeppBoy/Credere/pull/110). |
| Loan lifecycle | [Loan tests](../tests/Credere.Modules.Servicing.Tests/Domain/Loan/) verify events for activation, aging, cures, payments, payoff and terminal transitions, plus invalid commands, no-ops and replay against the [transition table](domain/loan-lifecycle.md#transition-table). |
| Payment allocation | All 12 [D2 reference cases](../tests/Credere.Modules.Servicing.Tests/Domain/PaymentAllocation/PaymentAllocationWaterfallTests.cs) and the waterfall properties passed. The owner approved [PA-01 through PA-10](https://github.com/ZeppBoy/Credere/pull/88#issuecomment-7168690893) and [PA-11 and PA-12](https://github.com/ZeppBoy/Credere/pull/88#issuecomment-7169052771). |
| SQL Server persistence | [Origination](https://github.com/ZeppBoy/Credere/pull/95) and [Servicing](https://github.com/ZeppBoy/Credere/pull/99) migration and repository tests verified separate schemas, `RowVersion` on aggregate state and rejection of stale writes. |
| Transactional history | [Application](../tests/Credere.Modules.Origination.Tests/Infrastructure/LoanApplicationRepositoryTests.cs) and [loan](../tests/Credere.Modules.Servicing.Tests/Infrastructure/ServicingRepositoryTests.cs) tests verified history appends, replay, restoration from current state and rollback on receipt conflicts. |
| Idempotency | [Origination](../tests/Credere.Modules.Origination.Tests/Application/OriginationFacadeTests.cs) and [Servicing](../tests/Credere.Modules.Servicing.Tests/Application/ServicingModuleTests.cs) exercised concurrent retries. Successful commands store per-handler receipts. Replaying acceptance and retrying commands after payoff left both outboxes and ledgers unchanged. |
| End-to-end SQL Server flow | [LoanLifecycleTests](../tests/Credere.Integration.Tests/M2/LoanLifecycleTests.cs) submitted and approved an application, accepted terms, delivered the persisted event, disbursed and activated one loan, applied aging, recorded two payments, cured the loan and verified a zero balance at payoff. |
| Module isolation | All seven [architecture tests](../tests/Credere.ArchitectureTests/ModuleBoundaryTests.cs) passed, including the dependency checks for all five modules. |

The [Origination aggregate](https://github.com/ZeppBoy/Credere/pull/90) also passed withdrawal and underwriting tests. [Accrual and payoff](https://github.com/ZeppBoy/Credere/pull/89) passed the owner-approved reference cases and property tests. The integration test delivers the committed `ApplicationAccepted` event through a test host under [ADR-0011](adr/0011-m2-module-contracts.md). The general outbox dispatcher remains planned for M4.

### Quality gates

[Coverlet](adr/0010-coverage-tool-coverlet-collector.md) measured each project with its own tests. Each module layer cleared 85% without adding hits from the end-to-end suite. Counts use distinct executable source lines per file.

| Code | Lines covered | Coverage | Target |
|---|---:|---:|---:|
| Origination Application | 332 / 332 | 100.00% | ≥85% |
| Origination Domain | 335 / 339 | 98.82% | ≥85% |
| Servicing Application | 420 / 468 | 89.74% | ≥85% |
| Servicing Domain | 715 / 742 | 96.36% | ≥85% |
| Core | 1,017 / 1,028 | 98.93% | ≥90% |
| Shared | 6 / 6 | 100.00% | ≥90% |

Stryker.NET measured **89.47%** for Core against the 80% target. Of 741 scored mutants, 654 were killed, 9 timed out, 74 survived and 4 had no coverage. The APRC subset scored **87.12%** against the [M1 plan](plans/m1.md) target of 85%.

## M3 — Documents module + Banker UI

| Area | Status |
|---|---|
| `Credere.Modules.Documents` skeleton | Implemented |
| Next.js `web/` skeleton | Implemented |
| QuestPDF agreement/schedule/receipt generation | Planned |
| Mongo blob storage | Planned |
| Banker UI routes | Planned |
| NextAuth + IdentityServer | Planned |

## M4 — Reporting + Batch + Outbox

| Area | Status |
|---|---|
| `Credere.Modules.Reporting` skeleton | Implemented |
| `Credere.Batch` host skeleton | Implemented |
| Reporting projections | Planned |
| `OutboxDispatcher` | Planned |
| Daily accrual + aging job | Planned |

## M5 — MCP server

| Area | Status |
|---|---|
| `Credere.Modules.Ai` skeleton | Implemented |
| `Credere.Mcp` host skeleton | Implemented |
| Six MCP tools | Planned |
| Authorization + Langfuse instrumentation | Planned |

## M6 — AI agents

| Area | Status |
|---|---|
| Credit-decisioning agent | Planned |
| Early-warning agent | Planned |
| Collections agent | Planned |
| `PolicyFilter` deterministic guardrails | Planned |
| Agent-session persistence to Mongo | Planned |
| Banker-UI AI panels | Planned |

## M7 — Evals + full observability

| Area | Status |
|---|---|
| Golden datasets (≥200 scenarios per agent) | Planned |
| LLM-as-judge with versioning | Planned |
| CI regression gate | Planned |
| Aspire OTLP dashboard integration | Planned |

## Cross-cutting

| Area | Status |
|---|---|
| `Credere.ArchitectureTests` (NetArchTest, boundary enforcement) | Implemented |
| `docker-compose.yml` (SQL Server, Mongo, Langfuse, OTEL collector) | Implemented |
| Documentation set (this directory) | Implemented |
| CI pipeline | Planned (M7) |

## Cadence

This document is updated at the end of each milestone and whenever a user asks "what works today?" It is the single source of truth for delivery status. If `README.md` claims something, this document must confirm it.
