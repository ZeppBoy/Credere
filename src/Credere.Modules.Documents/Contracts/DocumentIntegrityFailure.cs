using Credere.Core.Results;

namespace Credere.Modules.Documents.Contracts;

/// <summary>The PDF failed integrity verification.</summary>
public sealed record DocumentIntegrityFailure : DomainError
{
    /// <summary>Creates the error without exposing document data.</summary>
    public DocumentIntegrityFailure()
        : base("document-integrity-failure", "The PDF failed integrity verification.")
    {
    }
}
