using Credere.Modules.Documents.Contracts;
using FluentAssertions;
using Xunit;

namespace Credere.Modules.Documents.Tests.Contracts;

public sealed class DocumentErrorTests
{
    [Fact]
    public void Code_GenerationAndStorageErrors_AreDistinctAndStable()
    {
        new DocumentTooLarge().Code.Should().Be("document-too-large");
        new DocumentBlobMissing().Code.Should().Be("document-blob-missing");
        new DocumentIntegrityFailure().Code.Should().Be("document-integrity-failure");
    }
}
