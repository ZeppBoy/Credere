using NodaTime;

namespace Credere.Modules.Documents.Contracts;

/// <summary>Published document metadata. ContentHash is lowercase SHA-256 hex and SchemaVersion identifies the layout.</summary>
public sealed record DocumentMetadata(
    DocumentId Id,
    Guid LoanReference,
    Guid? PaymentReference,
    DocumentType Type,
    string ContentHash,
    long ByteLength,
    Instant GeneratedAt,
    Guid GeneratedByCorrelationId,
    int SchemaVersion);
