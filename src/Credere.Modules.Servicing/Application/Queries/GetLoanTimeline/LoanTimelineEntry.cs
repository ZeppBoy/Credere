using NodaTime;

namespace Credere.Modules.Servicing.Application.Queries.GetLoanTimeline;

/// <summary>A loan history entry without its payload or command identifiers.</summary>
/// <param name="Version">Position in the loan event stream.</param>
/// <param name="EventType">The stored event name.</param>
/// <param name="OccurredAt">Business date of the event.</param>
/// <param name="RecordedAt">Instant at which the event was recorded.</param>
public sealed record LoanTimelineEntry(long Version, string EventType, LocalDate OccurredAt, Instant RecordedAt);
