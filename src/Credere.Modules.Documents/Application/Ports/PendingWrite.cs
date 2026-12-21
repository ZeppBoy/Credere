using NodaTime;

namespace Credere.Modules.Documents.Application.Ports;

/// <summary>The reservation and fencing values required for conditional replacement or publication.</summary>
internal sealed record PendingWrite(
    GenerationKey Key,
    StoredDocument Candidate,
    string CultureName,
    string InputFingerprint,
    Guid OwnerToken,
    Instant ExpiresAt,
    ulong RowVersion);
