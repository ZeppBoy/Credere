# ADR-0013 — Document storage, committed delivery and immutable inputs

**Status** Accepted 2026-12-16 for [M3 decisions D2, D4 and D5](https://github.com/ZeppBoy/Credere/issues/121#issuecomment-7776620131). Implementation is planned for M3. The owner reserved the final disclosure template and jurisdiction for review before rendering.

## Context

A banker must be able to retrieve the agreement after disbursement and the receipt after payment, even if the API restarts. M2 commits events with the loan but exercises delivery only in a test host. The general dispatcher and Reporting arrive in M4. Current balances and product settings can change before delivery. SQL Server and MongoDB do not share a transaction.

## Decision

### D2 — Reserve before writing the PDF

Keep [SQL Server and MongoDB](0002-hybrid-persistence-sqlserver-mongodb.md). Documents reserves a stable blob id in SQL before inserting bounded PDF bytes in Mongo. It verifies length and SHA-256 before committing SQL metadata, history, the handler receipt and `DocumentGenerated` together. Only committed metadata makes a document visible. A durable reservation lets a worker resume after any crash, including loss of a SQL commit response. The [storage protocol](../modules/documents.md#storage-and-recovery) protects active writes and committed blobs during recovery.

### D4 — Deliver three committed events in M3

Extend the [M2 host handoff](0011-m2-module-contracts.md) to the API host for `ApplicationAccepted`, `LoanDisbursed` and `PaymentRecorded`. Each publisher exposes a bounded view of committed events through its facade. The host translates to subscriber-owned commands. A receipt per handler and event id makes redelivery safe. Acknowledge only that subscription after success. The [general dispatcher](0005-transactional-outbox.md), other subscribers and their retry policies remain M4 work. The [delivery contract](../architecture.md#7-outbox-and-dispatch) defines restart and takeover.

### D5 — Preserve the input at the business event

Bind the agreement to the exact accepted version and the schedule fixed at disbursement. Preserve the approved disclosure, including Core's two-place `AprcResult.Disclosed`. The receipt reproduces the recorded allocation. Use private, immutable source records for additional agreement data and keep the published v1 events unchanged. Documents receives a complete [snapshot](../modules/documents.md#snapshot-ownership) and performs no financial calculation or Reporting lookup.

This decision does not establish a source for financial values absent from M2. [The disclosure source](https://github.com/ZeppBoy/Credere/issues/121#issuecomment-7776801951) needs owner confirmation. Missing inputs block agreement generation.

## Consequences

- Recovery requires durable records in two stores and a reconciliation worker. An in-memory cleanup queue would lose the blob id on a crash.
- Delivery is at least once. A synchronous callback alone could lose an event after commit. Marking a row globally dispatched in M3 could skip Reporting in M4.
- Publishers retain the original inputs for replay. An old event without its required snapshot cannot be repaired from today's loan or by guessing a disclosure.
- The API needs no module internals, broker, object store or new project. The general dispatcher can reuse the three mappings and subscriber identities.
