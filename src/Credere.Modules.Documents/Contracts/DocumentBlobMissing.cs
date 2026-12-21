using Credere.Core.Results;

namespace Credere.Modules.Documents.Contracts;

/// <summary>The committed PDF is missing.</summary>
public sealed record DocumentBlobMissing : DomainError
{
    /// <summary>Creates the error without exposing document data.</summary>
    public DocumentBlobMissing()
        : base("document-blob-missing", "The committed PDF is missing.")
    {
    }
}
