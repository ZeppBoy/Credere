using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Credere.Modules.Documents.IntegrationEvents;
using Credere.Shared.IntegrationEvents;
using NodaTime;

namespace Credere.Modules.Documents.Infrastructure;

internal static class Publication
{
    internal static JsonSerializerOptions Json { get; } = new()
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new InstantJsonConverter(), new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    private static readonly int Version = typeof(DocumentGenerated).GetCustomAttribute<VersionAttribute>()?.Version
        ?? throw new InvalidOperationException("Missing DocumentGenerated version.");

    internal static void Stage(DocumentsDbContext db, PendingRow pending, Instant now)
    {
        var metadata = pending.Metadata();
        var generated = new DocumentGenerated(Guid.NewGuid(), metadata.Id, metadata.LoanReference,
            metadata.PaymentReference, metadata.Type, metadata.ContentHash, metadata.ByteLength,
            metadata.GeneratedAt, metadata.SchemaVersion, metadata.GeneratedByCorrelationId);
        var payload = JsonSerializer.Serialize(generated, Json);
        db.Documents.Add(DocumentFields.Copy(metadata, new DocumentRow { MongoBlobId = pending.MongoBlobId }));
        db.DocumentEvents.Add(new DocumentEventRow(Guid.NewGuid(), pending.Id, 1, nameof(DocumentGenerated),
            Version, payload, metadata.GeneratedAt, now, generated.CorrelationId, pending.CommandId));
        db.Outbox.Add(new OutboxMessage(generated.EventId, now, nameof(DocumentGenerated), Version, payload));
        db.Receipts(pending.Type).Add(new CommandReceipt(pending.CommandId, now, JsonSerializer.Serialize(pending.Id)));
        db.PendingWrites.Remove(pending);
    }
}
