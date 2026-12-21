namespace Credere.Modules.Documents.Application.Ports;

/// <summary>A permanent exclusion from publication, issued after SQL rules out active and committed references.</summary>
internal sealed record RetiredBlob(Guid BlobId);
