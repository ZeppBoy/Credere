using Credere.Core.Results;
using Credere.Modules.Documents.Contracts;

namespace Credere.Modules.Documents.Application.Ports;

/// <summary>Transactional SQL operations for generation, replay and restart recovery (ADR-0013).</summary>
internal interface IGenerationStore
{
    Task<DocumentId?> FindReceiptAsync(GenerationKey key, CancellationToken cancellationToken);

    // A retry needs the original layout and culture before rendering again.
    Task<PendingWrite?> FindPendingAsync(GenerationKey key, CancellationToken cancellationToken);

    // Recheck the receipt, reject conflicting inputs or active ownership, and allocate the stable blob id
    // only for a new reservation. For an expired attempt return the existing candidate under a new lease.
    Task<Result<GenerationReservation, DomainError>> ReserveAsync(
        GenerationKey key, DocumentMetadata candidate, string cultureName, string inputFingerprint,
        CancellationToken cancellationToken);

    // A changed output requires a fresh id. Fence the previous write and retire its blob in the same transaction.
    Task<Result<PendingWrite, DomainError>> ReplaceBlobAsync(
        PendingWrite owned, string contentHash, long byteLength, CancellationToken cancellationToken);

    // After verification, check ownership and row version, commit metadata, history, receipt and outbox
    // together, then retire the pending write. Re-read the receipt after an uncertain commit.
    Task<Result<DocumentId, DomainError>> FinalizeAsync(PendingWrite owned, CancellationToken cancellationToken);

    // Take over only expired rows, atomically renewing their leases before returning them.
    Task<IReadOnlyList<PendingWrite>> ClaimExpiredAsync(int limit, CancellationToken cancellationToken);

    // Keep retirement markers across restarts. Page past them even if an individual delete fails.
    Task<IReadOnlyList<RetiredBlob>> ReadRetiredAsync(
        Guid? afterBlobId, int limit, CancellationToken cancellationToken);

    Task<StoredDocument?> FindCommittedAsync(DocumentId id, CancellationToken cancellationToken);

    Task<IReadOnlyList<DocumentMetadata>> ListCommittedAsync(
        Guid loanReference, int limit, int offset, CancellationToken cancellationToken);
}
