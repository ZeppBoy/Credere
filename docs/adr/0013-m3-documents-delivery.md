# ADR-0013 — Document storage, committed delivery and immutable inputs

**Status:** Accepted 2026-12-16 for [M3 decisions D2, D4 and D5](https://github.com/ZeppBoy/Credere/issues/121#issuecomment-7776620131). Implementation is planned for M3. The owner reserved the final disclosure template and jurisdiction for review before rendering.

## Context

A banker must be able to retrieve the agreement after disbursement and the receipt after payment, even if the API restarts. M2 commits events with the loan but exercises delivery only in a test host. The general dispatcher and Reporting arrive in M4. Current balances and product settings can change before delivery. SQL Server and MongoDB do not share a transaction.

## Decision

### D2 — Reserve before writing the PDF

Keep [SQL Server and MongoDB](0002-hybrid-persistence-sqlserver-mongodb.md). Documents reserves a stable blob id in SQL before inserting bounded PDF bytes in Mongo. It verifies length and SHA-256 before committing SQL metadata, history, the handler receipt and `DocumentGenerated` together. Only committed metadata makes a document visible. A durable reservation lets a worker resume after any crash, including loss of a SQL commit response. The [storage protocol](../modules/documents.md#storage-and-recovery) protects active writes and committed blobs during recovery.

### D4 — Deliver three committed events in M3

Extend the [M2 host handoff](0011-m2-module-contracts.md) to the API host for `ApplicationAccepted`, `LoanDisbursed` and `PaymentRecorded`. Each publisher exposes a bounded view of committed events through its facade. The host translates to subscriber-owned commands. A receipt per handler and event id makes redelivery safe. Acknowledge only that subscription after success. The [general dispatcher](0005-transactional-outbox.md), other subscribers and their retry policies remain M4 work. The [delivery contract](../architecture.md#7-outbox-and-dispatch) applies ADR-0005 backoff separately to each subscription and defines restart and takeover.

### D5 — Preserve the input at the business event

Under the [owner's disclosure decision](https://github.com/ZeppBoy/Credere/issues/121#issuecomment-7778298609), Origination computes the disclosure when the borrower accepts. A separate vectors-first task owns this calculation. Agreement generation depends on that task and on owner review of the jurisdiction and template.

- **Inputs.** Use the approved `DecidedTerms` for the application and version, contractual fees and the product assumptions fixed for acceptance. Origination needs the assumed disbursement and first payment dates, day count, frequency and repayment method to establish the dated cash flows. Never derive assumptions from a later treasury confirmation.
- **Outputs.** Use Core's `IAprcCalculator` for APRC. Persist `AprcResult.Disclosed`, total amount payable, fees and assumptions with the accepted version, history, receipt and outbox event in one transaction. The [Origination contract](../modules/origination.md#accepted-inputs-for-documents) specifies the proposed event change. Keep the underwriting `DecidedTerms` unchanged and publish the disclosure alongside those terms in `ApplicationAccepted` v2. This avoids changing `ApplicationDecided` or letting the caller supply calculated figures. Upcast v1 for intent delivery without inventing a disclosure.
- **Agreement.** [Documents](../modules/documents.md#snapshot-ownership) compares principal, nominal rate, term and fees. Only a difference in one of those four terms constitutes a mismatch. The agreement retains the original figures and assumptions even if disbursement happens on a different date. Servicing supplies the actual dated rows for the separate schedule PDF. The receipt reproduces the recorded allocation. Documents performs no financial calculation or Reporting lookup.

## Consequences

- Recovery requires durable records in two stores and a reconciliation worker. An in-memory cleanup queue would lose the blob id on a crash.
- Delivery is at least once. A synchronous callback alone could lose an event after commit. Marking a row globally dispatched in M3 could skip Reporting in M4.
- Publishers retain the original inputs for replay. An old event without its required snapshot cannot be repaired from today's loan or by guessing a disclosure.
- The API needs no module internals, broker, object store or new project. The general dispatcher can reuse the three mappings and subscriber identities.
