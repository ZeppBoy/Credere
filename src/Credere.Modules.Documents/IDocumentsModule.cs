using Credere.Core.Results;
using Credere.Modules.Documents.Application.Commands.GenerateLoanAgreement;
using Credere.Modules.Documents.Application.Commands.GenerateReceipt;
using Credere.Modules.Documents.Application.Commands.GenerateSchedule;
using Credere.Modules.Documents.Contracts;

namespace Credere.Modules.Documents;

/// <summary>Generates and retrieves loan documents. A replay returns the original document id.</summary>
public interface IDocumentsModule
{
    /// <summary>Generates the agreement using the immutable accepted disclosure.</summary>
    Task<Result<DocumentId, DomainError>> GenerateLoanAgreementAsync(
        GenerateLoanAgreement command, CancellationToken cancellationToken);

    /// <summary>Generates a schedule from the original dated rows.</summary>
    Task<Result<DocumentId, DomainError>> GenerateScheduleAsync(
        GenerateSchedule command, CancellationToken cancellationToken);

    /// <summary>Generates a receipt from the recorded payment and allocation.</summary>
    Task<Result<DocumentId, DomainError>> GenerateReceiptAsync(
        GenerateReceipt command, CancellationToken cancellationToken);

    /// <summary>Returns committed metadata for a document.</summary>
    Task<Result<DocumentMetadata, DomainError>> GetMetadataAsync(
        DocumentId id, CancellationToken cancellationToken);

    /// <summary>Opens a verified, read-only PDF at position zero. The caller disposes the stream.</summary>
    Task<Result<Stream, DomainError>> OpenBlobAsync(
        DocumentId id, CancellationToken cancellationToken);

    /// <summary>Lists committed documents newest first, then by id. Limit is 1–101 and offset is non-negative.</summary>
    Task<Result<IReadOnlyList<DocumentMetadata>, DomainError>> ListForLoanAsync(
        Guid loanReference, int limit, int offset, CancellationToken cancellationToken);
}
