using Credere.Core.Results;

namespace Credere.Modules.Documents.Application.Ports;

/// <summary>Binary storage keyed only by the stable id allocated in SQL.</summary>
internal interface IBlobStore
{
    // Never overwrite. On duplicate key or uncertain outcome the caller verifies the stored bytes.
    Task InsertIfAbsentAsync(Guid blobId, ReadOnlyMemory<byte> pdf, CancellationToken cancellationToken);

    // Bound the read to 15 MiB. Report absent and damaged bytes separately from operational failures.
    Task<Result<ReadOnlyMemory<byte>, DomainError>> ReadAsync(Guid blobId, CancellationToken cancellationToken);

    // Only a durably retired id is eligible. Repeated cleanup also catches writes from fenced owners.
    Task DeleteAsync(RetiredBlob retired, CancellationToken cancellationToken);
}
