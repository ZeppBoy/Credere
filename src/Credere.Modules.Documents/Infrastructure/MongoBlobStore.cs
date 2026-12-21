using Credere.Core.Results;
using Credere.Modules.Documents.Application.Ports;
using Credere.Modules.Documents.Contracts;
using Microsoft.EntityFrameworkCore;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Credere.Modules.Documents.Infrastructure;

internal sealed class MongoBlobStore(IMongoDatabase database, DbContextOptions<DocumentsDbContext> options) : IBlobStore
{
    internal const string CollectionName = "documents.blobs";
    private readonly IMongoCollection<BsonDocument> _blobs = database.GetCollection<BsonDocument>(CollectionName)
        .WithReadPreference(ReadPreference.Primary)
        .WithReadConcern(ReadConcern.Majority)
        .WithWriteConcern(WriteConcern.WMajority);

    // Use BSON subtype 4 explicitly, independent of global serializer defaults.
    private static BsonBinaryData Key(Guid id) => new(id, GuidRepresentation.Standard);

    public async Task InsertIfAbsentAsync(Guid blobId, ReadOnlyMemory<byte> pdf, CancellationToken cancellationToken)
    {
        if (pdf.Length is <= 0 or > BlobIntegrity.MaximumBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(pdf));
        }

        var document = new BsonDocument { { "_id", Key(blobId) }, { "pdf", new BsonBinaryData(pdf.ToArray()) } };
        try
        {
            await _blobs.InsertOneAsync(document, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            // A previous attempt won. Finalization verifies the winning bytes against SQL.
        }
        catch (Exception ex) when (ex is MongoConnectionException or MongoWriteConcernException or TimeoutException ||
            ex is MongoWriteException { WriteConcernError: not null })
        {
            // The server may have committed before the connection broke. Never overwrite an uncertain write.
            var read = await ReadAsync(blobId, cancellationToken).ConfigureAwait(false);
            if (!read.IsSuccess)
            {
                throw;
            }
        }
    }

    public async Task<Result<ReadOnlyMemory<byte>, DomainError>> ReadAsync(
        Guid blobId, CancellationToken cancellationToken)
    {
        // Bound the projection on the server, including when the stored BSON has been damaged.
        var binary = new BsonDocument("$eq", new BsonArray { new BsonDocument("$type", "$pdf"), "binData" });
        var size = new BsonDocument("$binarySize", "$pdf");
        var fits = new BsonDocument("$lte", new BsonArray { size, BlobIntegrity.MaximumBytes });
        var bounded = new BsonDocument("$cond", new BsonArray { fits, "$pdf", BsonNull.Value });
        var projection = new BsonDocument("pdf", new BsonDocument("$cond",
            new BsonArray { binary, bounded, BsonNull.Value }));
        var row = await _blobs.Find(new BsonDocument("_id", Key(blobId)))
            .Project<BsonDocument>(projection).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (row is null)
        {
            return Result<ReadOnlyMemory<byte>, DomainError>.Failure(new DocumentBlobMissing());
        }

        if (row["pdf"] is not BsonBinaryData { SubType: BsonBinarySubType.Binary, Bytes.Length: > 0 } value)
        {
            return Result<ReadOnlyMemory<byte>, DomainError>.Failure(new DocumentIntegrityFailure());
        }

        return Result<ReadOnlyMemory<byte>, DomainError>.Success(value.Bytes);
    }

    public async Task DeleteAsync(RetiredBlob retired, CancellationToken cancellationToken)
    {
        // Retirement is permanent. A late insert can require a later pass over the same marker.
        await using var db = new DocumentsDbContext(options);
        if (await SqlGenerationStore.EligibleRetirements(db)
            .AnyAsync(row => row.BlobId == retired.BlobId, cancellationToken).ConfigureAwait(false))
        {
            await _blobs.DeleteOneAsync(new BsonDocument("_id", Key(retired.BlobId)), cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
