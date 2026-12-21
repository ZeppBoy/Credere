namespace Credere.Shared.IntegrationEvents;

/// <summary>A committed outbox row, including unreadable rows so a sweep can advance past them.</summary>
/// <param name="EventId">The publisher's row key and paging cursor.</param>
/// <param name="Payload">The verified event, or null for unreadable data or a mismatched id.</param>
public sealed record CommittedEvent<TEvent>(Guid EventId, TEvent? Payload)
    where TEvent : class, IIntegrationEvent;
