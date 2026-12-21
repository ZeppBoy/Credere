using Credere.Shared.IntegrationEvents;
using FluentAssertions;
using Xunit;

namespace Credere.Shared.Tests.IntegrationEvents;

public sealed class CommittedEventTests
{
    [Version(1)]
    private sealed record SampleHappened(Guid EventId) : IIntegrationEvent;

    [Fact]
    public void CommittedEvent_ReadableRow_ExposesTheVerifiedEventAndCursor()
    {
        var payload = new SampleHappened(Guid.NewGuid());
        var row = new CommittedEvent<SampleHappened>(payload.EventId, payload);

        row.EventId.Should().Be(payload.EventId);
        row.Payload.Should().Be(payload);
    }

    [Fact]
    public void CommittedEvent_UnreadableRow_KeepsTheCursorWithoutAPayload()
    {
        var rowId = Guid.NewGuid();
        var row = new CommittedEvent<SampleHappened>(rowId, null);

        row.EventId.Should().Be(rowId);
        row.Payload.Should().BeNull();
    }
}
