# Module — Documents

**Status** Planned (M3). Only the empty facade and registration exist today. [ADR-0013](../adr/0013-m3-documents-delivery.md) records the [owner's decisions](https://github.com/ZeppBoy/Credere/issues/121#issuecomment-7776620131).

Documents generates an agreement on disbursement, a receipt for each recorded payment (including payoff), and a schedule PDF on request. It owns the PDFs, SQL metadata and generation receipts. It captures no signatures and makes no claim that a document was signed.

## Public contract

`IDocumentsModule.cs` lives at the root of `src/Credere.Modules.Documents/`. `DocumentsModule.cs` registers it through `AddDocumentsModule`. M3-C3 places the DTOs in `Contracts/` as listed in [the issue](https://github.com/ZeppBoy/Credere/issues/123). They use Core money, percentages, terms and immutable schedules, NodaTime dates and instants, and the Shared command marker. Only Documents defines `DocumentId`. References to loans, payments and source applications are opaque GUIDs with no cross-schema foreign keys.

```csharp
public interface IDocumentsModule
{
    Task<Result<DocumentId, DomainError>> GenerateLoanAgreementAsync(
        GenerateLoanAgreement command, CancellationToken cancellationToken);
    Task<Result<DocumentId, DomainError>> GenerateScheduleAsync(
        GenerateSchedule command, CancellationToken cancellationToken);
    Task<Result<DocumentId, DomainError>> GenerateReceiptAsync(
        GenerateReceipt command, CancellationToken cancellationToken);
    Task<Result<DocumentMetadata, DomainError>> GetMetadataAsync(
        DocumentId id, CancellationToken cancellationToken);
    Task<Result<Stream, DomainError>> OpenBlobAsync(
        DocumentId id, CancellationToken cancellationToken);
    Task<Result<IReadOnlyList<DocumentMetadata>, DomainError>> ListForLoanAsync(
        Guid loanReference, CancellationToken cancellationToken);
}

public readonly record struct DocumentId(Guid Value);
public enum DocumentType { LoanAgreement, AmortizationSchedule, PaymentReceipt }

public sealed record DocumentMetadata(
    DocumentId Id, Guid LoanReference, Guid? PaymentReference, DocumentType Type,
    string ContentHash, long ByteLength, Instant GeneratedAt,
    Guid GeneratedByCorrelationId, int SchemaVersion);

public sealed record GenerateLoanAgreement(
    Guid CommandId, Guid LoanReference, LoanAgreementData Data, Guid CorrelationId) : ICommand;
public sealed record GenerateSchedule(
    Guid CommandId, Guid LoanReference, AmortizationSchedule Schedule, Guid CorrelationId) : ICommand;
public sealed record GenerateReceipt(
    Guid CommandId, Guid LoanReference, Guid PaymentReference, ReceiptData Data,
    Guid CorrelationId) : ICommand;

public sealed record LoanAgreementData(
    Guid SourceReference, int AcceptedTermsVersion, Instant AcceptedAt, string Product,
    Money Principal, Percentage NominalRate, LoanTerm Term, string DayCountConvention,
    PaymentFrequency Frequency, string Repayment, LocalDate DisbursementDate,
    LocalDate FirstPaymentDate, AmortizationSchedule Schedule, AgreementDisclosure Disclosure);

public sealed record AgreementDisclosure(
    string BorrowerName, string CreditorName, Percentage DisclosedAprc,
    Money TotalPayable, string Assumptions, string Jurisdiction, string TemplateVersion);

public sealed record ReceiptData(
    LocalDate EffectiveDate, Money Amount, Money FeesAllocated, Money PastDueInterestAllocated,
    Money CurrentInterestAllocated, Money PrincipalAllocated, Money Excess,
    Money NewFeesOutstanding, Money NewPastDueInterest, Money NewCurrentInterest,
    Money NewRemainingPrincipal, string State);
```

A payment reference is required only for a receipt and absent otherwise. `SchemaVersion` identifies the PDF layout. It is independent of the accepted terms, disclosure template and event versions. `GeneratedAt` comes from the injected `IClock` and stays fixed on replay. `ContentHash` is the lowercase hexadecimal SHA-256 of the exact stored bytes. Every blob has media type `application/pdf`. The caller owns the returned read-only stream, positioned at zero, and disposes it.

Listing returns only committed metadata for that reference, newest `GeneratedAt` first, then ascending document id for ties. An empty list also covers pending generation. The host checks loan access before listing and checks the returned loan reference against the authorized resource before opening a stream. Only Documents can see Mongo ids and pending rows.

### Errors

Use [ADR-0006](../adr/0006-error-semantics.md) and sealed public errors derived from `DomainError` with stable codes and no personal data in messages.

| Result | Meaning |
|---|---|
| `ValidationError` | Empty ids, missing snapshot fields, invalid versions, inconsistent currencies or a disclosure with more than two meaningful decimal places. |
| `ConflictingTerms` | Accepted terms, dated schedule or disclosure do not match. Never substitute a newer version. |
| `ConcurrencyConflict` | Another writer still owns the reservation and no successful receipt is visible. Retry the same command. |
| `NotFound("Document", id.Value)` | No committed metadata for this id, for either lookup. |
| `DocumentTooLarge` (`document-too-large`) | The renderer exceeded the byte limit. Publish nothing. |
| `DocumentBlobMissing` (`document-blob-missing`) | Metadata exists but the referenced blob is absent. |
| `DocumentIntegrityFailure` (`document-integrity-failure`) | Stored bytes fail length, size or digest verification. Return no bytes. |

The three Documents errors take no payload. Missing and damaged committed blobs are operational failures. The host reports a server error with a correlation id. Store outages, cancellation and rendering exceptions must never masquerade as a missing document or a successful command.

## Snapshot ownership

The [host adapters](../architecture.md#crossing-a-module-boundary) copy these fields into Documents DTOs. All inputs must be fixed by disbursement for an agreement and by payment commit for a receipt. The host never accepts client-supplied PDF content, rates or allocations.

| Input | Producer and immutable source |
|---|---|
| Automatic command and correlation ids | Publisher's `EventId` and `CorrelationId`. For a schedule request the caller supplies the command and correlation ids. |
| `LoanReference`, `PaymentReference` | Servicing's `LoanId.Value` and, for receipts, `PaymentId.Value`. |
| `SourceReference`, `AcceptedTermsVersion`, `Product`, `Principal`, `NominalRate`, `Term` | Origination fixes the application id, version and terms at acceptance. Servicing copies them from the intent into `LoanDisbursed`. |
| `AcceptedAt`, `BorrowerName` | [Origination](origination.md#accepted-inputs-for-documents) owns the acceptance instant and applicant name for that exact version. Exclude birth date, income, debt and underwriting rationale. |
| `DayCountConvention`, `Frequency`, `Repayment`, `DisbursementDate`, `FirstPaymentDate`, `Schedule` | [Servicing](servicing.md#document-inputs) freezes product settings and dates in `LoanDisbursed` and persists the original ordered schedule in the same transaction. Copy the repayment enum name verbatim. |
| `CreditorName`, `Jurisdiction`, `TemplateVersion` | The owner-approved, versioned creditor and disclosure template for these terms. Pin the selection with the disclosure. The applicant's country and server culture do not determine jurisdiction. |
| `DisclosedAprc`, `TotalPayable`, `Assumptions` | Required from the approved disclosure for those terms and dated cash flows. The APRC field is Core's `AprcResult.Disclosed` in percent units. **Source pending owner decision** below. |
| All `ReceiptData` fields | Servicing's `PaymentRecorded` supplies effective date, amount, the nine like-named `Allocation` fields and the resulting `State` enum name. Preserve excess for return separately from allocated amounts. Never query subsequent balances. |

**Open prerequisite for D5.** M2 has the Core calculator but no persisted disclosure. [The source question on #121](https://github.com/ZeppBoy/Credere/issues/121#issuecomment-7776801951) proposes binding an approved disclosure to the application version and verifying it against the actual disbursement. No cash flows, charges, totals or values may be inferred. If inputs are missing or mismatched, leave the agreement delivery pending, report the reason without personal data and emit no document. The owner must review the final template and jurisdiction before M3-01 renders an agreement. The fields above specify the data handoff and do not certify a complete legal template.

## Integration events

The sole published record lives in `IntegrationEvents/DocumentGenerated.cs`. Reporting is a planned M4 subscriber.

```csharp
[Version(1)]
public sealed record DocumentGenerated(
    Guid EventId, DocumentId DocumentId, Guid LoanReference, Guid? PaymentReference,
    DocumentType Type, string ContentHash, long ByteLength, Instant GeneratedAt,
    int SchemaVersion, Guid CorrelationId) : IIntegrationEvent;
```

Use a new outbox id for the generated event and the command's correlation id. Copy the remaining fields from committed metadata. Exclude the blob key, PDF, disclosure, party details and payment breakdown. No incoming publisher type appears in Documents. The API host owns the `IIntegrationEventHandler<T>` adapters under `src/Credere.Api/IntegrationEvents/`. Internal Documents handlers live under `Application/Commands/{GenerateLoanAgreement,GenerateSchedule,GenerateReceipt}/` and `Application/Queries/{GetMetadata,OpenBlob,ListForLoan}/`.

## Rendering

`Application/Ports/` separates the internal typed PDF renderer, SQL generation store and blob store. The renderer takes a validated snapshot, pinned layout and explicit culture. It writes to a bounded output stream. The SQL port owns reservations, receipts, finalization and committed reads. The blob port inserts by reserved id, reads back bytes and supports conditional cleanup. Keep QuestPDF, EF and Mongo types inside their implementations.

- `Rendering/LoanAgreement/` prints the approved disclosures and original schedule. [Directive (EU) 2023/2225](https://eur-lex.europa.eu/legal-content/EN/TXT/?uri=CELEX%3A32023L2225), Article 21(1), especially points (g) and (h), covers agreement information. Article 30 and Annex III, Part I, remark (d) govern the APR calculation and precision. Print [Credere's disclosed percentage](../domain/aprc.md#rounding) with exactly two decimal places, including trailing zeros. Never round the solver's raw fraction or calculate a new APRC.
- `Rendering/AmortizationSchedule/` prints the same original rows in index order, including dates, balances, capitalised interest, interest due, principal due and total payment. A request uses `IServicingModule.GetScheduleAsync` through the host.
- `Rendering/PaymentReceipt/` prints the payment reference, date, amount, allocation, excess and resulting balances from the event.
- Every page carries Credere, type, loan reference, layout version and page numbering. Keep the selected culture and layout stable across recovery.

## Storage and recovery

Use one binary PDF per Mongo `documents.blobs` document. Limit the PDF to **15 MiB (15,728,640 bytes)** inclusive, leaving 1 MiB below [MongoDB 7's 16 MiB BSON limit](https://www.mongodb.com/docs/v7.0/reference/limits/#bson-documents) for the envelope. Stop writing at the limit if another byte would be required. Reject empty output. Do not store the snapshot in Mongo.

1. Check `documents.CommandReceipts_<Handler>` by `CommandId` before rendering. Return the stored `DocumentId` immediately on a hit. Validate a new command, render and hash the bounded output.
2. In a short SQL transaction reserve `DocumentId` and a unique stable `MongoBlobId` in `documents.PendingWrites`, unique on handler and command id. Persist the metadata candidate, pinned culture and layout, input fingerprint and ownership token with expiry and row version. Use the injected clock for lease expiry. Recheck the receipt under the reservation lock to close the race with a concurrent finalization. A competing retry reloads the receipt or reservation. Reject a different input fingerprint on a pending command with `ConflictingTerms`. Only the current owner may advance it.
3. Insert the binary under that Mongo id without overwriting existing data. On duplicate key or uncertain write, read the existing bytes. Verify length and SHA-256 against the reservation before continuing. Never replace or publish conflicting bytes.
4. In one SQL transaction check ownership and row version, insert `documents.Documents` (metadata plus unique private blob id), append generation history, write the handler receipt and one `documents.Outbox` row, and retire the reservation. A failed commit exposes none of these changes. On an uncertain outcome re-read SQL before taking further action.
5. On startup and periodically, reconcile expired reservations with a conditional ownership change. A verified blob allows finalization directly from the reservation. If no blob exists, keep the command retryable. Redelivery or a repeated schedule request can re-render from identical inputs. Before retrying with different PDF bytes, fence the old writer and reserve a fresh blob id. PDF bytes need not be deterministic.
6. For abandoned or conflicting writes, durably mark the old id for cleanup under the same concurrency check. Never reuse that id. A cleanup worker may delete only that exact retired id after excluding both committed references and active reservations. Retirement must prevent any subsequent publication of the id. Recheck retired ids for late writes. An expired lease alone is never permission to delete. Keep a retryable marker through failed cleanup and process restarts.

Only the final SQL transaction publishes a document. Metadata queries never join pending rows. On every blob open, verify the complete bounded content against SQL before exposing the first byte. A damaged or absent committed blob requires investigation, never automatic replacement.

## Verification planned for M3

- Compare Verify.Xunit snapshots of extracted text for all three PDFs. Check every printed row, disclosed APRC, allocations, excess, footer and page breaks against approved inputs. Inspect rendered pages for clipping. Snapshot acceptance requires owner review.
- Against real SQL Server and MongoDB, exercise the size boundary, concurrent commands, rollback, restart at each write boundary, lost acknowledgements, a stale writer racing cleanup, missing bytes and same-length corruption. Verify one visible document, one successful receipt and one event per handler and command.
- Replay committed events after subsequent payments and changed product settings. Verify stable snapshots, no second receipt for excess or payoff, and no agreement on missing or mismatched inputs.
