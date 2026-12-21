using Credere.Modules.Documents.Contracts;
using Credere.Shared.IntegrationEvents;
using NodaTime;

namespace Credere.Modules.Documents.IntegrationEvents;

/// <summary>Published once per successful generation alongside the metadata and receipt.</summary>
[Version(1)]
public sealed record DocumentGenerated(
    Guid EventId,
    DocumentId DocumentId,
    Guid LoanReference,
    Guid? PaymentReference,
    DocumentType Type,
    string ContentHash,
    long ByteLength,
    Instant GeneratedAt,
    int SchemaVersion,
    Guid CorrelationId) : IIntegrationEvent;
