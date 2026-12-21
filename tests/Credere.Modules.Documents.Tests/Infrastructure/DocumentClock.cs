using NodaTime;

namespace Credere.Modules.Documents.Tests.Infrastructure;

internal sealed class DocumentClock : IClock
{
    internal Instant Now { get; set; } = Instant.FromUnixTimeTicks(1);
    public Instant GetCurrentInstant() => Now;
}
