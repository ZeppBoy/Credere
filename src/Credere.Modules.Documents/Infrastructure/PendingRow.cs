using Credere.Modules.Documents.Application.Ports;
using NodaTime;

namespace Credere.Modules.Documents.Infrastructure;

internal sealed class PendingRow : DocumentFields
{
    public Guid CommandId { get; set; }
    public required string CultureName { get; set; }
    public required string InputFingerprint { get; set; }
    public Guid OwnerToken { get; set; }
    public Instant ExpiresAt { get; set; }

    internal PendingWrite Snapshot() => new(new(Type, CommandId), Stored(), CultureName,
        InputFingerprint, OwnerToken, ExpiresAt, RowVersion);
}
