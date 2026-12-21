# HTTP API — `Credere.Api`

**Status:** Planned (M3-06, M3-07). Nothing here exists in code yet: `Credere.Api` serves only `/health` and the OpenAPI document. The decisions behind it are in [ADR-0014](adr/0014-m3-api-auth.md); the owner approves the issuer, audience, permissions and facade additions when this document merges.

This is the wire contract between the banker workbench ([`frontend.md`](frontend.md)) and the M2 and M3 facades. It covers only what the M3 UI needs. Withdrawal, accrual, aging, write-off, restructuring and recovery stay off the HTTP surface until a milestone needs them. The AI and MCP hosts have their own contracts ([`ai/`](ai/overview.md)).

`Credere.Api` is a composition root (AGENTS.md §3). Each endpoint validates transport input, builds one facade command or query, calls it, and maps the `Result` to HTTP. It holds no business logic. Registration goes through `MapCredereEndpoints`, authentication through `AddCredereAuthentication` (created empty in M3-C4).

## Conventions

| Topic | Rule |
|---|---|
| Base path | `/api/v1`. `/health` and the OpenAPI document are outside it and anonymous. |
| Format | JSON, `camelCase`, `System.Text.Json`. Unknown request fields are rejected with 400. |
| Ids | GUID strings in lowercase `D` format. Route ids that don't parse return 404, not 400. |
| `Money` | `{ "amount": "10000.00", "currency": "EUR" }`. The amount is a decimal string with a `.` separator, never a JSON number, so JavaScript never rounds it. Requests accept up to two decimals, as `Money.Create` does. |
| `Percentage` | A decimal string in percent units, in a field whose name ends in `Percent`: `"nominalRatePercent": "5"` means 5%. |
| `LoanTerm` | Whole months, in a field named `termMonths`. |
| Dates | `LocalDate` as `yyyy-MM-dd`. Every business date is explicit in the request; the API never derives one from the clock (AGENTS.md §5, [ADR-0011](adr/0011-m2-module-contracts.md)). |
| Instants | ISO 8601 UTC, `2026-11-25T09:00:00Z`. |
| Enums | The member name as a string (`"PastDue"`). |
| Idempotency | Every `POST` requires an `Idempotency-Key` header holding a GUID. It becomes the command's `CommandId` ([ADR-0007](adr/0007-command-idempotency.md)). A missing or malformed key is 400. A retry with the same key returns the original outcome. |
| Correlation | An optional `X-Correlation-Id` header holds a GUID that becomes the command's `CorrelationId`. When absent the API generates one. The response always echoes it in `X-Correlation-Id`, and every problem response carries it. |
| Caching | Authenticated responses send `Cache-Control: private, no-store`. |
| Lists | Bounded: `limit` (default 50, maximum 100) and `offset` (default 0). Order is fixed per endpoint. The envelope is `{ "items": [...], "nextOffset": 50 }`, and `nextOffset` is `null` on the last page. The API asks the facade for `limit + 1` rows to know whether another page exists, so the facade accepts a limit up to 101 ([Facade additions](#facade-additions-required)). A `limit` or `offset` outside its range is 400. |
| Personal data | Detail responses carry what the banker needs and no more. List responses carry no date of birth, income or debt figures. Nothing in a URL or query string is personal data. Logs hold ids and codes, never bodies (AGENTS.md §10). |

## Authorization

Every endpoint under `/api/v1` requires a JWT bearer token issued by the configured authority ([ADR-0014](adr/0014-m3-api-auth.md)), with audience `credere-api`. Permissions are OAuth scopes in the token's `scope` claim.

| Scope | Allows |
|---|---|
| `credere.applications.read` | List and read applications |
| `credere.applications.submit` | Submit an application |
| `credere.applications.decide` | Record the underwriting decision |
| `credere.applications.accept` | Record the borrower's acceptance of the terms |
| `credere.loans.read` | List and read loans, schedules, timelines, disbursement intents and payoff quotes |
| `credere.loans.disburse` | Confirm a disbursement (treasury step) |
| `credere.loans.activate` | Activate a loan |
| `credere.loans.payments` | Record a payment |
| `credere.loans.payoff` | Execute a payoff |
| `credere.documents.read` | List documents and read their metadata and bytes |
| `credere.documents.generate` | Request the amortization schedule PDF |

Demo identities (development issuer only): `banker` holds every scope; `viewer` holds the three `.read` scopes. A deployment with a real provider maps its own roles to these scopes.

M3 has no per-loan or per-application ownership: every authorized banker sees every record. A document endpoint requires `credere.documents.read` (or `.generate` for the request) and also `credere.loans.read`, because a document is available only when its loan is.

## Errors

Failures use `application/problem+json` ([RFC 9457](https://www.rfc-editor.org/rfc/rfc9457)):

A business failure (here a 422) has no `errors` member:

```json
{
  "type": "urn:credere:error:invalid-state-transition",
  "title": "Invalid state transition",
  "status": 422,
  "detail": "Activate not allowed from PastDue: …",
  "code": "invalid-state-transition",
  "correlationId": "5c0f…"
}
```

A validation failure is always a 400 and is the only response with `errors`, which maps a camelCase field name to its messages:

```json
{
  "type": "urn:credere:error:validation",
  "title": "Validation failed",
  "status": 400,
  "code": "validation",
  "correlationId": "5c0f…",
  "errors": { "amount": ["…"] }
}
```

`code` is the `DomainError.Code`. Messages contain no personal data. Each case maps to exactly one status. Mapping, central in `A/Transport/` ([ADR-0006](adr/0006-error-semantics.md), extended by ADR-0014):

| Source | Status | Notes |
|---|---|---|
| Malformed JSON, bad or missing header, query parse failure, `limit` or `offset` out of range | 400 | `code: "bad-request"` |
| A route id that does not parse as a GUID | 404 | `code: "not-found"`. This is never 400, so a route id has one outcome |
| `ValidationError` | 400 | `code: "validation"`; `errors` keyed by the camelCase field |
| No or invalid token | 401 | `WWW-Authenticate: Bearer`; no problem body detail |
| Valid token without the scope | 403 | `code: "forbidden"` |
| `NotFound` | 404 | Also a missing document or a missing loan |
| `ConcurrencyConflict` | 409 | The caller may retry the same request with the same key |
| `InvalidStateTransition`, `ConflictingTerms` | 422 | |
| `StaleTermsVersion` (Origination) | 422 | Adds `expected` and `actual` as integers |
| `PayoffQuoteStale` (Servicing) | 422 | Adds `quotedTotal` and `currentTotal` as `Money` |
| `DocumentBlobMissing`, `DocumentIntegrityFailure`, `DocumentTooLarge` (Documents) | 500 | Logged with the correlation id; no bytes returned |
| Any other `DomainError`, any exception | 500 | A signal that a mapping is missing. The body shows only the correlation id |

A mutating request that the facade accepts but that changes nothing returns the original success (a replay). The API does not distinguish a replay from a first call.

## Endpoints

### Applications (Origination)

Facade: `IOriginationModule`.

| Method and path | Scope | Facade call | Success |
|---|---|---|---|
| `GET /api/v1/applications` | `applications.read` | `ListAsync` | 200 `Page<ApplicationSummary>` |
| `GET /api/v1/applications/{id}` | `applications.read` | `GetAsync` | 200 `Application`; 404 when `null` |
| `POST /api/v1/applications` | `applications.submit` | `SubmitAsync` | 201 `{ "id" }`, `Location: /api/v1/applications/{id}` |
| `POST /api/v1/applications/{id}/decision` | `applications.decide` | `DecideAsync` | 200 `Decision` |
| `POST /api/v1/applications/{id}/acceptance` | `applications.accept` | `AcceptTermsAsync` | 204 |

`GET /applications` query parameters: `state` (repeatable, `LoanApplicationState`), `product`, `submittedAfter` and `submittedBefore` (instants), `limit`, `offset`. Order: `submittedAt` descending, then id.

```ts
type Money = { amount: string; currency: string };

type ApplicationSummary = {
  id: string; applicantName: string; product: string;
  requestedPrincipal: Money; requestedTermMonths: number;
  state: LoanApplicationState; lastOutcome: DecisionOutcome | null;
  submittedAt: string;
};

type Application = {
  id: string; product: string; state: LoanApplicationState;
  applicant: {
    applicantId: string; fullName: string; dateOfBirth: string; countryCode: string;
    monthlyIncome: Money; monthlyDebtPayments: Money;
  };
  requestedTerms: { principal: Money; termMonths: number };
  decidedTerms: { principal: Money; nominalRatePercent: string; termMonths: number } | null;
  termsVersion: number;
  lastOutcome: DecisionOutcome | null; lastRationale: string | null;
  submittedAt: string;
};

// POST /applications
type SubmitApplicationRequest = {
  applicant: Application["applicant"];
  product: string;                      // 1–32 characters of A–Z, 0–9, '-' and '_'
  requestedTerms: Application["requestedTerms"];
};

// POST /applications/{id}/decision
type DecideApplicationRequest = {
  outcome: "Approve" | "Decline" | "HumanReview";
  rationale: string;
  finalTerms: Application["decidedTerms"];   // required for Approve, absent otherwise
};
type Decision = {
  id: string; outcome: DecisionOutcome; rationale: string;
  finalTerms: Application["decidedTerms"]; termsVersion: number; state: LoanApplicationState;
};

// POST /applications/{id}/acceptance
type AcceptTermsRequest = {
  termsVersion: number;              // 422 stale-terms-version when it is not current
  assumedDisbursementDate: string;   // required, yyyy-MM-dd; entered by the operator
};
```

`assumedDisbursementDate` is the date the borrower's disclosure assumes for drawdown. The operator enters it, and the API never supplies a default (see Conventions, Dates). A missing, null or malformed value returns 400 with `errors.assumedDisbursementDate`, the same shape as any other field error, and nothing is written. Origination derives the first payment date from it, so the request carries no payment date. The acceptance instant (`AcceptedAt`) comes from the host clock and is not a request field. The workbench pre-fills the field with the next business day in Europe/Kyiv, where a business day is Monday to Friday and M3 knows no public holidays. That is a recorded limitation: the operator can change the date, and the API treats a prefilled and a typed value alike. The decision is on [#143](https://github.com/ZeppBoy/Credere/issues/143#issuecomment-7913565882) and #151.

Recording acceptance can also fail with a 400 whose `errors` holds a `disclosure` entry: Origination computes the disclosure when the borrower accepts (the "Accepted inputs for Documents" section of [origination.md](modules/origination.md), added by M3-C1 in #138), and missing inputs or a rejected calculation leave the application `Approved` with nothing written. The cause is configuration, not the request, so the message tells the operator to contact an administrator and the same request can be retried once the inputs exist.

The summary's `applicantName` is the only personal field in a list. A decision's `rationale` is operator-entered text and must not hold personal data beyond what the application already shows.

### Disbursement intents and loans (Servicing)

Facade: `IServicingModule`. An intent is created by the host's delivery of `ApplicationAccepted` ([servicing.md](modules/servicing.md#handoff-from-origination)), not by an endpoint. It appears after the borrower's acceptance is committed and delivered, which is asynchronous: the UI shows "awaiting handoff" and polls with a bounded backoff.

| Method and path | Scope | Facade call | Success |
|---|---|---|---|
| `GET /api/v1/disbursement-intents` | `loans.read` | `ListDisbursementIntentsAsync` (new) | 200 `Page<DisbursementIntent>` |
| `GET /api/v1/disbursement-intents/{id}` | `loans.read` | `GetDisbursementIntentAsync` | 200 `DisbursementIntent`; 404 when `null` |
| `POST /api/v1/disbursement-intents/{id}/disbursement` | `loans.disburse` | `DisburseAsync` | 201 `{ "loanId" }`, `Location: /api/v1/loans/{loanId}` |
| `GET /api/v1/loans` | `loans.read` | `ListAsync` | 200 `Page<LoanSummary>` |
| `GET /api/v1/loans/{id}` | `loans.read` | `GetAsync` | 200 `Loan`; 404 when `null` |
| `GET /api/v1/loans/{id}/schedule` | `loans.read` | `GetScheduleAsync` | 200 `Schedule`; 404 when `null` |
| `GET /api/v1/loans/{id}/timeline` | `loans.read` | `GetLoanTimelineAsync` (new) | 200 `Page<TimelineEntry>`; 404 when the loan is missing |
| `POST /api/v1/loans/{id}/activation` | `loans.activate` | `ActivateAsync` | 204 |
| `POST /api/v1/loans/{id}/payments` | `loans.payments` | `RecordPaymentAsync` | 200 `Payment` |
| `GET /api/v1/loans/{id}/payoff-quote` | `loans.read` | `QuotePayoffAsync` | 200 `PayoffQuote` |
| `POST /api/v1/loans/{id}/payoff` | `loans.payoff` | `ExecutePayoffAsync` | 200 `PayoffResult` |

Query parameters. Intents: `state` (`Pending` or `Disbursed`), `sourceReference` (the application id; this is how the UI finds the intent for an application), `limit`, `offset`; order: `id`. Loans: `state` (repeatable), `product`, `disbursedFrom`, `disbursedTo`, `limit`, `offset`; order: `disbursementDate` descending, then id. Timeline: `limit` and `offset`; order: history version descending (newest first), and the UI reverses a page for display. Payoff quote: `payoffDate` (required).

```ts
type Percent = string;   // decimal string in percent units

type DisbursementIntent = {
  id: string; sourceReference: string;           // the application id
  acceptedTermsVersion: number; product: string;
  terms: { principal: Money; nominalRatePercent: Percent; termMonths: number };
  state: "Pending" | "Disbursed"; loanId: string | null;
};

// POST /disbursement-intents/{id}/disbursement
type DisburseRequest = { disbursementDate: string; firstPaymentDate: string };

type LoanSummary = {
  id: string; sourceReference: string; product: string; state: LoanState;
  principal: Money; remainingPrincipal: Money;
  disbursementDate: string; daysPastDue: number | null;
};

type Loan = {
  id: string; sourceReference: string; termsVersion: number; product: string; state: LoanState;
  principal: Money; remainingPrincipal: Money; feesOutstanding: Money;
  pastDueInterest: Money; currentInterest: Money;
  nominalRatePercent: Percent; dayCountConvention: string; termMonths: number;
  frequency: string; repayment: "Annuity" | "Differentiated" | "InterestOnlyBullet";
  disbursementDate: string; firstPaymentDate: string; accruedThroughDate: string;
  pastDueThreshold: number; defaultThreshold: number; daysPastDue: number | null;
};

type Schedule = { rows: ScheduleRow[] };
type ScheduleRow = {
  index: number; paymentDate: string; openingBalance: Money; capitalisedInterest: Money;
  interestDue: Money; principalDue: Money; totalPayment: Money; closingBalance: Money;
};

// GET /loans/{id}/timeline, newest first
type TimelineEntry = {
  version: number;          // the loan's history stream version
  eventType: string;        // the history event name, such as "LoanActivated"
  occurredAt: string;       // business date
  recordedAt: string;       // instant
};

// POST /loans/{id}/activation
type ActivateRequest = { effectiveDate: string };

// POST /loans/{id}/payments
type RecordPaymentRequest = { amount: Money; effectiveDate: string };
type Payment = { paymentId: string; allocation: PaymentAllocation; state: LoanState };
type PaymentAllocation = {
  feesAllocated: Money; pastDueInterestAllocated: Money; currentInterestAllocated: Money;
  principalAllocated: Money; excess: Money;
  newFeesOutstanding: Money; newPastDueInterest: Money; newCurrentInterest: Money;
  newRemainingPrincipal: Money;
};

// GET /loans/{id}/payoff-quote?payoffDate=…
type PayoffQuote = {
  loanId: string; payoffDate: string; principal: Money; pastDueInterest: Money;
  currentInterest: Money; fees: Money; total: Money;
};

// POST /loans/{id}/payoff
type ExecutePayoffRequest = { payoffDate: string; quotedTotal: Money };   // 422 payoff-quote-stale
type PayoffResult = { paymentId: string; allocation: PaymentAllocation };
```

The API shows what Servicing computed. It recalculates no interest, allocation or total. A positive `excess` means the loan is fully paid and the overpayment awaits return ([payment-allocation.md](domain/payment-allocation.md)); the UI shows it and offers no action on it.

The Servicing facade validates that `effectiveDate` and `firstPaymentDate` fit the product calendar, and returns `ValidationError` with the field name. The API checks only the format.

### Documents (Documents module)

Facade: `IDocumentsModule` ([documents.md](modules/documents.md)). The agreement and the receipts are generated by the host's committed-event delivery (M3-04), never on request, so they have no create endpoint. The amortization schedule PDF is generated on request, as the Documents contract specifies, through one endpoint. The API shows what exists.

| Method and path | Scope | Facade call | Success |
|---|---|---|---|
| `POST /api/v1/loans/{id}/documents/schedule` | `documents.generate`, `loans.read` | `IServicingModule.GetScheduleAsync`, then `GenerateScheduleAsync` | 201 `{ "documentId" }`, `Location: /api/v1/documents/{documentId}` |
| `GET /api/v1/loans/{id}/documents` | `documents.read`, `loans.read` | `ListForLoanAsync` | 200 `Page<DocumentMetadata>` |
| `GET /api/v1/documents/{id}` | `documents.read`, `loans.read` | `GetMetadataAsync` | 200 `DocumentMetadata` |
| `GET /api/v1/documents/{id}/content` | `documents.read`, `loans.read` | `OpenBlobAsync` | 200 `application/pdf` stream |

```ts
type DocumentMetadata = {
  id: string; loanId: string; paymentId: string | null;
  type: "LoanAgreement" | "AmortizationSchedule" | "PaymentReceipt";
  contentHash: string;       // lowercase hex SHA-256 of the stored bytes
  byteLength: number; generatedAt: string;
};
```

The schedule request takes no body. The host reads the loan's original dated rows from Servicing (404 when the loan is missing), maps them into the Documents schedule record, and calls `GenerateScheduleAsync` with the `Idempotency-Key` as `CommandId` and the request's correlation id. It renders nothing itself and recalculates nothing. A retry with the same key returns the original document id; a new key creates another schedule document, so the workbench offers the action only while the loan's listing holds no `AmortizationSchedule` and uses one key per click. Generation is synchronous: the response arrives after the document is committed, or with an error from [Errors](#errors).

The listing is newest first and takes `limit` and `offset`, with the same envelope and lookahead as every list (the facade's `ListForLoanAsync` takes `limit` 1–101 and `offset`, [documents.md](modules/documents.md)). Absence from one page proves nothing: a page of newer receipts can hide an older agreement or schedule. Before the UI treats "loan past `Disbursed` with no agreement yet" as pending, or offers another schedule request, it follows `nextOffset` until it is `null`. A pending agreement is then polled with a bounded backoff, and the poll reads every page again.

The content endpoint streams the verified bytes with `Content-Type: application/pdf`, `Content-Length`, `ETag` set to the content hash, `Content-Disposition: inline; filename="<type>-<id>.pdf"`, `X-Content-Type-Options: nosniff` and `Cache-Control: private, no-store`. It checks the token's scopes, then that the metadata's loan reference belongs to a loan before it opens the stream. A missing blob or a failed integrity check returns no bytes and a 500 ([Errors](#errors)); a missing document is 404. The API never renders, rewrites or accepts PDF content.

## UI routes to endpoints

Routes are those of [`frontend.md`](frontend.md#routes-planned-by-milestone). Server components call the API with the session's token; client components and form submissions go through `/api/proxy/*` ([ADR-0014](adr/0014-m3-api-auth.md)).

| Route | Reads | Actions |
|---|---|---|
| `/` | `GET /applications?state=Approved`; `GET /disbursement-intents?state=Pending`; `GET /loans?state=PastDue&state=InGrace` | Links only |
| `/applications` | `GET /applications` | |
| `/applications/[id]` | `GET /applications/{id}`; `GET /disbursement-intents?sourceReference={id}` | `POST …/decision`; `POST …/acceptance`; `POST /disbursement-intents/{id}/disbursement` |
| `/loans` | `GET /loans` | |
| `/loans/[id]` | `GET /loans/{id}`; `…/schedule`; `…/timeline`; `…/documents` | `POST …/activation`; `POST …/payments`; `POST …/documents/schedule` |
| `/loans/[id]/payoff` | `GET /loans/{id}`; `GET …/payoff-quote` | `POST …/payoff` |
| `/documents/[id]` | `GET /documents/{id}`; `GET /documents/{id}/content` (embedded viewer) | |

### The demo flow

One operator drives the journey that the Playwright test in M3-10 follows. Each step has its own permission and its own button, so approval, acceptance and treasury confirmation are never one click.

| Step | Endpoint | Scope | Performed by |
|---|---|---|---|
| 1. Application exists | `POST /applications` | `applications.submit` | Demo data, created through the endpoint; no M3 screen |
| 2. Approve | `POST /applications/{id}/decision` | `applications.decide` | Operator |
| 3. Record borrower acceptance | `POST /applications/{id}/acceptance` with `termsVersion` and `assumedDisbursementDate` | `applications.accept` | Operator, on the borrower's behalf (no borrower login in M3). The form pre-fills the date; the operator confirms or changes it |
| 4. Intent appears | none: host delivers `ApplicationAccepted` | none | System |
| 5. Confirm disbursement | `POST /disbursement-intents/{id}/disbursement` | `loans.disburse` | Operator in the treasury role |
| 6. Agreement generated | none: host delivers `LoanDisbursed` | none | System |
| 7. Activate | `POST /loans/{id}/activation` | `loans.activate` | Operator; before the first payment |
| 8. Record payment | `POST /loans/{id}/payments` | `loans.payments` | Operator |
| 9. Receipt generated | none: host delivers `PaymentRecorded` | none | System |
| 10. Quote and execute payoff | `GET …/payoff-quote`; `POST …/payoff` | `loans.read`; `loans.payoff` | Operator |

## Facade additions required

These additions are not in the merged facades. They are public signatures (AGENTS.md §13), approved on this document's PR and implemented in M3-C3, after M3-C1 and M3-C2 merge, with working implementations and tests. M3-06 consumes them through the HTTP endpoints and edits no facade; M3-04 later adds its delivery members to the same interfaces. The order is proposed on #138 and #123 and awaits the coordinator's confirmation. Each follows ADR-0008, ADR-0012 and the file layout of the existing slices.

```csharp
// IOriginationModule — fields appended to the existing filter, in place of a new method.
public sealed record ApplicationListFilters(
    IReadOnlyList<LoanApplicationState>? States,
    ProductCode? Product,
    Instant? SubmittedAfter,
    Instant? SubmittedBefore,
    int Limit,            // 1–101: a page of at most 100, plus one lookahead row
    int Offset);          // ≥ 0; order: SubmittedAt descending, then Id

// IOriginationModule.ListAsync changes from Task<IReadOnlyList<ApplicationView>> to:
Task<Result<IReadOnlyList<ApplicationView>, DomainError>> ListAsync(
    ApplicationListFilters filters, CancellationToken cancellationToken);

// IServicingModule.ListAsync changes from Task<IReadOnlyList<LoanView>> to:
Task<Result<IReadOnlyList<LoanView>, DomainError>> ListAsync(
    LoanListFilters filters, CancellationToken cancellationToken);
// and gains:
Task<Result<IReadOnlyList<DisbursementIntentView>, DomainError>> ListDisbursementIntentsAsync(
    DisbursementIntentFilters filters, CancellationToken cancellationToken);
Task<Result<IReadOnlyList<LoanTimelineEntry>, DomainError>> GetLoanTimelineAsync(
    LoanId id, int limit, int offset,
    CancellationToken cancellationToken);   // NotFound when the loan is missing; limit 1–101; newest first

public sealed record DisbursementIntentFilters(
    DisbursementIntentState? State, Guid? SourceReference, int Limit, int Offset);   // Limit 1–101; order: Id

public sealed record LoanListFilters(              // existing fields, plus:
    IReadOnlyList<LoanState>? States, string? Product, LocalDate? DisbursedFrom, LocalDate? DisbursedTo,
    int Limit, int Offset);                         // Limit 1–101; order: DisbursementDate descending, then Id

public sealed record LoanTimelineEntry(long Version, string EventType, LocalDate OccurredAt, Instant RecordedAt);
```

- The timeline reads the loan's append-only history ([ADR-0004](adr/0004-append-only-history.md)): `StreamVersion`, `Type`, `OccurredAt` and `RecordedAt`, newest version first, at most `Limit` rows from `Offset`. It exposes no payload, command id or correlation id. The history is never loaded whole.
- Existing callers of the two filter records pass `Limit` and `Offset`, and callers of the two `ListAsync` methods handle the `Result`. The M2 tests and `ApplicationSamples` move to named arguments in M3-C3.
- The facades return up to `Limit` rows. A `Limit` outside 1–101 or a negative `Offset` returns `ValidationError` as a failed `Result`, and a missing loan on the timeline returns `NotFound` (ADR-0006); the API maps both, so nothing throws. The API validates its own bound first (`limit` 1–100) and then requests `limit + 1` rows; it returns the first `limit` and sets `nextOffset` to `offset + limit` only when the extra row came back. Tests cover a full page with exactly one more row (`nextOffset` set), a full page with none (`null`), `limit` 100 against the facade maximum, and the same for the timeline.
- Reporting-style aggregates (counts by state, portfolio totals) are not added. They arrive with Reporting in M4.

## Open items

- **Business time zone.** The UI pre-fills date fields with today's date. The zone that defines "today" for the demo is not set in any doc; the owner supplies it, and it is configuration, not code. Until then the UI leaves date fields empty.
- **Document inputs.** The document endpoints follow the [Documents contract](modules/documents.md). If M3-C1 changes it, this file changes in the same PR that merges second.
