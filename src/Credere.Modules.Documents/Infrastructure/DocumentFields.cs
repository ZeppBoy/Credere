using Credere.Modules.Documents.Application.Ports;
using Credere.Modules.Documents.Contracts;
using NodaTime;

namespace Credere.Modules.Documents.Infrastructure;

// The candidate and published tables have independent keys and no inheritance mapping.
internal abstract class DocumentFields
{
    public Guid Id { get; set; }
    public Guid LoanReference { get; set; }
    public Guid? PaymentReference { get; set; }
    public DocumentType Type { get; set; }
    public string ContentHash { get; set; } = string.Empty;
    public long ByteLength { get; set; }
    public Instant GeneratedAt { get; set; }
    public Guid GeneratedByCorrelationId { get; set; }
    public int SchemaVersion { get; set; }
    public Guid MongoBlobId { get; set; }
    public ulong RowVersion { get; set; }

    internal DocumentMetadata Metadata() => new(new DocumentId(Id), LoanReference, PaymentReference,
        Type, ContentHash, ByteLength, GeneratedAt, GeneratedByCorrelationId, SchemaVersion);

    internal StoredDocument Stored() => new(Metadata(), MongoBlobId);

    internal static T Copy<T>(DocumentMetadata metadata, T row) where T : DocumentFields
    {
        row.Id = metadata.Id.Value;
        row.LoanReference = metadata.LoanReference;
        row.PaymentReference = metadata.PaymentReference;
        row.Type = metadata.Type;
        row.ContentHash = metadata.ContentHash;
        row.ByteLength = metadata.ByteLength;
        row.GeneratedAt = metadata.GeneratedAt;
        row.GeneratedByCorrelationId = metadata.GeneratedByCorrelationId;
        row.SchemaVersion = metadata.SchemaVersion;
        return row;
    }
}
