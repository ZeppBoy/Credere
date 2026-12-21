namespace Credere.Shared.IntegrationEvents;

/// <summary>Reads committed events for one publisher-defined event type and subscriber.</summary>
public interface ICommittedOutboxReader<TEvent> where TEvent : class, IIntegrationEvent
{
    /// <summary>Reads eligible rows after the cursor in SQL id order, subject to the publisher's page cap.</summary>
    /// <param name="afterEventId">The last returned row id, or null to begin a sweep.</param>
    /// <param name="limit">A positive maximum number of rows.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    Task<IReadOnlyList<CommittedEvent<TEvent>>> ReadPendingAsync(
        Guid? afterEventId, int limit, CancellationToken cancellationToken);

    /// <summary>Idempotently acknowledges this subscription after a successful delivery.</summary>
    Task AcknowledgeAsync(Guid eventId, CancellationToken cancellationToken);

    /// <summary>Records a sanitized failure code and schedules retry unless already acknowledged.</summary>
    Task RecordFailureAsync(Guid eventId, string errorCode, CancellationToken cancellationToken);
}
