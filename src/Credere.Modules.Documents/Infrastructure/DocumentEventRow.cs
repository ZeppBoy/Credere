using NodaTime;

namespace Credere.Modules.Documents.Infrastructure;

internal sealed record DocumentEventRow(
    Guid Id, Guid StreamId, long StreamVersion, string Type, int EventVersion,
    string PayloadJson, Instant OccurredAt, Instant RecordedAt, Guid CorrelationId, Guid CommandId);
