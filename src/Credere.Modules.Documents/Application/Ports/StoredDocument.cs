using Credere.Modules.Documents.Contracts;

namespace Credere.Modules.Documents.Application.Ports;

/// <summary>Private storage reference paired with the metadata used to verify its bytes.</summary>
internal sealed record StoredDocument(DocumentMetadata Metadata, Guid BlobId);
