using Credere.Core.Results;

namespace Credere.Modules.Documents.Contracts;

/// <summary>The rendered PDF exceeds the size limit.</summary>
public sealed record DocumentTooLarge : DomainError
{
    /// <summary>Creates the error without exposing document data.</summary>
    public DocumentTooLarge()
        : base("document-too-large", "The rendered PDF exceeds the size limit.")
    {
    }
}
