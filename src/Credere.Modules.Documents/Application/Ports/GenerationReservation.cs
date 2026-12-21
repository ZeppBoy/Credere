using Credere.Modules.Documents.Contracts;

namespace Credere.Modules.Documents.Application.Ports;

/// <summary>Under the reservation lock a concurrent command may already have committed.</summary>
internal abstract record GenerationReservation
{
    private GenerationReservation()
    {
    }

    internal sealed record Completed(DocumentId Id) : GenerationReservation;

    internal sealed record Acquired(PendingWrite Write) : GenerationReservation;
}
