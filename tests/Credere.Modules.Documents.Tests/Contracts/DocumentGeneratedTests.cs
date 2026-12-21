using System.Reflection;
using Credere.Modules.Documents.IntegrationEvents;
using Credere.Shared.IntegrationEvents;
using FluentAssertions;
using Xunit;

namespace Credere.Modules.Documents.Tests.Contracts;

public sealed class DocumentGeneratedTests
{
    [Fact]
    public void DocumentGenerated_VersionOne_ExposesOnlyPublicationMetadata()
    {
        var type = typeof(DocumentGenerated);
        type.GetCustomAttribute<VersionAttribute>()!.Version.Should().Be(1);
        type.GetProperties().Select(property => property.Name).Should().BeEquivalentTo(
            "EventId", "DocumentId", "LoanReference", "PaymentReference", "Type",
            "ContentHash", "ByteLength", "GeneratedAt", "SchemaVersion", "CorrelationId");
    }

    [Fact]
    public void CommittedEvent_UnreadableDocumentEvent_PreservesRowIdForRetry()
    {
        var id = Guid.NewGuid();
        var unreadable = new CommittedEvent<DocumentGenerated>(id, null);

        unreadable.EventId.Should().Be(id);
        unreadable.Payload.Should().BeNull();
    }
}
