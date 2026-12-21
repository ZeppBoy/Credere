using NodaTime;

namespace Credere.Modules.Documents.Infrastructure;

internal sealed record CommandReceipt(Guid CommandId, Instant ReceivedAt, string OutcomeJson);
