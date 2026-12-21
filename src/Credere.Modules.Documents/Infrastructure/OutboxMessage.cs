using NodaTime;

namespace Credere.Modules.Documents.Infrastructure;

internal sealed record OutboxMessage(
    Guid Id, Instant OccurredAt, string Type, int EventVersion, string PayloadJson,
    Instant? DispatchedAt = null, int AttemptCount = 0, string? LastError = null);
