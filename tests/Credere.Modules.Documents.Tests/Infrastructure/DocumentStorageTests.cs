using System.Data.SqlTypes;
using System.Security.Cryptography;
using System.Text.Json;
using Credere.Core.Results;
using Credere.Modules.Documents.Application.Ports;
using Credere.Modules.Documents.Contracts;
using Credere.Modules.Documents.Infrastructure;
using Credere.Modules.Documents.IntegrationEvents;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MongoDB.Driver;
using Xunit;

namespace Credere.Modules.Documents.Tests.Infrastructure;

[Collection(nameof(StorageFixture))]
public sealed class DocumentStorageTests : IAsyncLifetime, IDisposable
{
    private static readonly CancellationToken Token = CancellationToken.None;
    private static readonly byte[] Pdf = "%PDF-original"u8.ToArray();
    private static readonly byte[] Changed = "%PDF-modified"u8.ToArray();
    private readonly DocumentClock _clock = new();
    private readonly Guid _loan = Guid.NewGuid();
    private readonly GenerationKey _key = new(DocumentType.LoanAgreement, Guid.NewGuid());
    private readonly DbContextOptions<DocumentsDbContext> _options;
    private readonly MongoClient _client;
    private readonly IMongoDatabase _database;

    public DocumentStorageTests(StorageFixture fixture)
    {
        // Each test owns both databases, including every row visible to unfiltered recovery scans.
        var name = $"Documents_{Guid.NewGuid():N}";
        _options = DocumentsDbContextFactory.Options(
            new SqlConnectionStringBuilder(fixture.Sql) { InitialCatalog = name }.ConnectionString);
        _client = new MongoClient(fixture.Mongo);
        _database = _client.GetDatabase(name);
    }

    private MongoBlobStore Blobs => new(_database, _options);
    private SqlGenerationStore Store => new(_options, _clock, Blobs);
    private IMongoCollection<BsonDocument> Collection => _database.GetCollection<BsonDocument>(MongoBlobStore.CollectionName);

    public async Task InitializeAsync()
    {
        await using var db = new DocumentsDbContext(_options);
        await db.Database.MigrateAsync(Token);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose() => _client.Dispose();

    private static string Hash(byte[] pdf) => Convert.ToHexStringLower(SHA256.HashData(pdf));

    private DocumentMetadata Candidate(GenerationKey key) =>
        new(new DocumentId(Guid.NewGuid()), _loan, key.Type == DocumentType.PaymentReceipt ? Guid.NewGuid() : null,
            key.Type, Hash(Pdf), Pdf.Length, _clock.Now, Guid.NewGuid(), 1);

    private async Task<PendingWrite> ReserveAsync(GenerationKey key, CancellationToken cancellationToken)
    {
        var result = await Store.ReserveAsync(key, Candidate(key), "en-GB", "original", cancellationToken);
        return result.Value.Should().BeOfType<GenerationReservation.Acquired>().Subject.Write;
    }

    private async Task SweepAsync(CancellationToken cancellationToken)
    {
        using var worker = new BlobReconciler(Store, Blobs, NullLogger<BlobReconciler>.Instance);
        await worker.ReconcileAsync(cancellationToken);
    }

    private async Task AssertPublishedAsync(PendingWrite write, CancellationToken cancellationToken)
    {
        var metadata = write.Candidate.Metadata;
        (await Store.FindPendingAsync(write.Key, cancellationToken)).Should().BeNull();
        (await Store.FindReceiptAsync(write.Key, cancellationToken)).Should().Be(metadata.Id);
        (await Store.FindCommittedAsync(metadata.Id, cancellationToken)).Should().Be(write.Candidate);
        await using var db = new DocumentsDbContext(_options);
        var history = await db.DocumentEvents.AsNoTracking().SingleAsync(
            row => row.StreamId == metadata.Id.Value, cancellationToken);
        history.CommandId.Should().Be(write.Key.CommandId);
        history.StreamVersion.Should().Be(1);
        var message = await db.Outbox.AsNoTracking().SingleAsync(row => row.PayloadJson == history.PayloadJson, cancellationToken);
        message.EventVersion.Should().Be(1);
        message.Type.Should().Be(nameof(DocumentGenerated));
        message.DispatchedAt.Should().BeNull();
        message.AttemptCount.Should().Be(0);
        var generated = JsonSerializer.Deserialize<DocumentGenerated>(message.PayloadJson, Publication.Json);
        generated.Should().Be(new DocumentGenerated(message.Id, metadata.Id, _loan, metadata.PaymentReference,
            metadata.Type, metadata.ContentHash, metadata.ByteLength, metadata.GeneratedAt,
            metadata.SchemaVersion, metadata.GeneratedByCorrelationId));
        message.PayloadJson.Should().NotContain(write.Candidate.BlobId.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reserve_AnotherKeyIsLocked_ProceedsWithoutWaiting(bool existing)
    {
        var other = new GenerationKey(_key.Type, Guid.NewGuid());
        if (existing)
        {
            await ReserveAsync(_key, Token);
            var previous = await ReserveAsync(other, Token);
            _clock.Now = previous.ExpiresAt;
        }

        // The first transaction keeps the production reservation lock until disposal. The second
        // session must be able to advance even when both keys lie in the same empty index gap.
        await using var first = new DocumentsDbContext(_options);
        await using var held = await first.Database.BeginTransactionAsync(Token);
        var locked = await SqlGenerationStore.LockAsync(first, _key, Token);
        (locked is not null).Should().Be(existing);

        await using var second = new SqlConnection(first.Database.GetConnectionString());
        await second.OpenAsync(Token);
        var options = new DbContextOptionsBuilder<DocumentsDbContext>(_options).UseSqlServer(second).Options;
        await using var db = new DocumentsDbContext(options);
        await db.Database.ExecuteSqlAsync($"SET LOCK_TIMEOUT 0", Token);
        var competing = new SqlGenerationStore(options, _clock, Blobs);
        var outcome = await competing.ReserveAsync(other, Candidate(other), "en-GB", "original", Token);
        outcome.Value.Should().BeOfType<GenerationReservation.Acquired>();

        var differentHandler = new GenerationKey(DocumentType.AmortizationSchedule, _key.CommandId);
        var independent = await competing.ReserveAsync(differentHandler, Candidate(differentHandler), "en-GB", "original", Token);
        independent.Value.Should().BeOfType<GenerationReservation.Acquired>();
    }

    [Fact]
    public async Task RecoveryFailure_WrappedDatabaseErrors_OnlyReportsSafeProviderDetails()
    {
        await using var db = new DocumentsDbContext(_options);
        Func<Task> fail = () => db.Database.ExecuteSqlAsync(
            $"THROW 51001, 'private database diagnostic', 7", Token);
        var sql = (await fail.Should().ThrowAsync<SqlException>()).Which;
        var wrapped = new DbUpdateException("private update context", sql);
        RecoveryFailure.Describe(wrapped).Should().Be("SqlException 51001, state 7, class 16");

        var document = new BsonDocument("_id", "private duplicate key");
        await Collection.InsertOneAsync(document, cancellationToken: Token);
        Func<Task> duplicate = () => Collection.InsertOneAsync(document, cancellationToken: Token);
        var mongo = (await duplicate.Should().ThrowAsync<MongoWriteException>()).Which;
        RecoveryFailure.Describe(mongo).Should().Be("MongoWriteException 11000");
        RecoveryFailure.Describe(new IOException("private context")).Should().Be(nameof(IOException));
    }

    [Fact]
    public async Task Reserve_SimultaneousRequests_OneOwnerAndOnePublication()
    {
        var attempts = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ =>
            Store.ReserveAsync(_key, Candidate(_key), "en-GB", "original", Token)));
        var owner = attempts.Single(result => result.IsSuccess).Value;
        attempts.Where(result => !result.IsSuccess).Should().OnlyContain(result => result.Error is ConcurrencyConflict);
        var write = ((GenerationReservation.Acquired)owner).Write;
        (await Store.ReserveAsync(_key, Candidate(_key), "en-GB", "other", Token)).Error.Should().BeOfType<ConflictingTerms>();
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Blobs.InsertIfAbsentAsync(write.Candidate.BlobId, Pdf, Token)));
        var results = await Task.WhenAll(Store.FinalizeAsync(write, Token), Store.FinalizeAsync(write, Token));
        results.Should().OnlyContain(result => result.Value == write.Candidate.Metadata.Id);
        var replay = await Store.ReserveAsync(_key, Candidate(_key), "en-GB", "other", Token);
        replay.Value.Should().Be(new GenerationReservation.Completed(write.Candidate.Metadata.Id));
        await AssertPublishedAsync(write, Token);
        await using var db = new DocumentsDbContext(_options);
        (await db.Outbox.CountAsync(Token)).Should().Be(1);
        (await db.Documents.CountAsync(Token)).Should().Be(1);
        (await db.Receipts(_key.Type).CountAsync(Token)).Should().Be(1);
    }

    [Fact]
    public async Task Finalize_SameCommandIdAcrossHandlers_IndependentReceipts()
    {
        foreach (var type in Enum.GetValues<DocumentType>())
        {
            var write = await ReserveAsync(new(type, _key.CommandId), Token);
            await Blobs.InsertIfAbsentAsync(write.Candidate.BlobId, Pdf, Token);
            (await Store.FinalizeAsync(write, Token)).IsSuccess.Should().BeTrue();
            await AssertPublishedAsync(write, Token);
        }

        await using var db = new DocumentsDbContext(_options);
        (await db.Outbox.CountAsync(Token)).Should().Be(3);
        db.Database.HasPendingModelChanges().Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Finalize_CommitFault_AtomicRollbackOrReceiptRecovery(bool afterCommit)
    {
        var write = await ReserveAsync(_key, Token);
        await Blobs.InsertIfAbsentAsync(write.Candidate.BlobId, Pdf, Token);
        var options = new DbContextOptionsBuilder<DocumentsDbContext>(_options)
            .AddInterceptors(new CommitFault(afterCommit)).Options;
        var interrupted = new SqlGenerationStore(options, _clock, Blobs);
        if (afterCommit)
        {
            (await interrupted.FinalizeAsync(write, Token)).Value.Should().Be(write.Candidate.Metadata.Id);
        }
        else
        {
            Func<Task> publish = () => interrupted.FinalizeAsync(write, Token);
            await publish.Should().ThrowAsync<IOException>();
            await using var db = new DocumentsDbContext(_options);
            (await db.Documents.AnyAsync(Token)).Should().BeFalse();
            (await db.DocumentEvents.AnyAsync(Token)).Should().BeFalse();
            (await db.Outbox.AnyAsync(Token)).Should().BeFalse();
            (await Store.FindReceiptAsync(_key, Token)).Should().BeNull();
            (await Store.FindPendingAsync(_key, Token)).Should().Be(write);
        }

        _clock.Now = write.ExpiresAt;
        await SweepAsync(Token);
        await SweepAsync(Token);
        await AssertPublishedAsync(write, Token);
    }

    [Fact]
    public async Task Recover_MissingBlob_LeavesPinnedCandidateForRetry()
    {
        var write = await ReserveAsync(_key, Token);
        (await Store.ListCommittedAsync(_loan, 1, 0, Token)).Should().BeEmpty();
        (await Store.FindCommittedAsync(write.Candidate.Metadata.Id, Token)).Should().BeNull();
        (await Store.FinalizeAsync(write, Token)).Error.Should().BeOfType<DocumentBlobMissing>();
        (await Store.ClaimExpiredAsync(1, Token)).Should().BeEmpty();
        _clock.Now = write.ExpiresAt;
        await SweepAsync(Token);
        var retry = await Store.ReserveAsync(_key, Candidate(_key) with { SchemaVersion = 2 }, "fr-FR", "original", Token);
        var next = ((GenerationReservation.Acquired)retry.Value).Write;
        next.Candidate.Should().Be(write.Candidate);
        next.CultureName.Should().Be(write.CultureName);
        next.OwnerToken.Should().NotBe(write.OwnerToken);
        next.RowVersion.Should().NotBe(write.RowVersion);
        await Blobs.InsertIfAbsentAsync(next.Candidate.BlobId, Pdf, Token);
        (await Store.FinalizeAsync(write, Token)).Error.Should().BeOfType<ConcurrencyConflict>();
        (await Store.FinalizeAsync(next with { RowVersion = write.RowVersion }, Token)).Error.Should().BeOfType<ConcurrencyConflict>();
        (await Store.FinalizeAsync(next, Token)).IsSuccess.Should().BeTrue();
        await AssertPublishedAsync(next, Token);
    }

    [Fact]
    public async Task Recover_DuplicateConflictingBytes_FencesOldIdAndCleansLateWrites()
    {
        var write = await ReserveAsync(_key, Token);
        var id = write.Candidate.BlobId;
        await Blobs.InsertIfAbsentAsync(id, Changed, Token);
        await Blobs.InsertIfAbsentAsync(id, Pdf, Token);
        (await Store.FinalizeAsync(write, Token)).Error.Should().BeOfType<DocumentIntegrityFailure>();
        await Blobs.DeleteAsync(new(id), Token);
        (await Blobs.ReadAsync(id, Token)).Value.ToArray().Should().Equal(Changed);
        _clock.Now = write.ExpiresAt;
        await SweepAsync(Token);
        (await Blobs.ReadAsync(id, Token)).Error.Should().BeOfType<DocumentBlobMissing>();
        (await Store.FindReceiptAsync(_key, Token)).Should().BeNull();

        var retry = await ReserveAsync(_key, Token);
        retry.Candidate.BlobId.Should().NotBe(id);
        await Blobs.InsertIfAbsentAsync(id, Pdf, Token);
        (await Store.FinalizeAsync(write, Token)).Error.Should().BeOfType<ConcurrencyConflict>();
        (await Store.ReplaceBlobAsync(write, Hash(Changed), Changed.Length, Token)).Error.Should().BeOfType<ConcurrencyConflict>();
        var next = (await Store.ReplaceBlobAsync(retry, Hash(Changed), Changed.Length, Token)).Value;
        await Blobs.InsertIfAbsentAsync(next.Candidate.BlobId, Changed, Token);
        (await Store.FinalizeAsync(next, Token)).IsSuccess.Should().BeTrue();
        await Blobs.DeleteAsync(new(next.Candidate.BlobId), Token);
        await SweepAsync(Token);
        (await Blobs.ReadAsync(id, Token)).Error.Should().BeOfType<DocumentBlobMissing>();
        (await Blobs.ReadVerifiedAsync(next.Candidate, Token)).Value.ToArray().Should().Equal(Changed);
        var first = (await Store.ReadRetiredAsync(null, 1, Token)).Single();
        (await Store.ReadRetiredAsync(first.BlobId, 1, Token)).Should().ContainSingle().Which.Should().NotBe(first);
        await AssertPublishedAsync(next, Token);
    }

    [Fact]
    public async Task Cleanup_InterruptedAfterRetirement_RestartDeletesOnlyRetiredBytes()
    {
        var original = await ReserveAsync(_key, Token);
        var oldId = original.Candidate.BlobId;
        await Blobs.InsertIfAbsentAsync(oldId, Pdf, Token);
        var replacement = (await Store.ReplaceBlobAsync(original, Hash(Changed), Changed.Length, Token)).Value;
        await Blobs.InsertIfAbsentAsync(replacement.Candidate.BlobId, Changed, Token);

        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        Func<Task> cleanup = () => Blobs.DeleteAsync(new(oldId), cancelled.Token);
        await cleanup.Should().ThrowAsync<OperationCanceledException>();
        (await Store.ReadRetiredAsync(null, 1, Token)).Should().ContainSingle().Which.BlobId.Should().Be(oldId);
        (await Blobs.ReadVerifiedAsync(original.Candidate, Token)).IsSuccess.Should().BeTrue();

        await SweepAsync(Token);
        (await Blobs.ReadAsync(oldId, Token)).Error.Should().BeOfType<DocumentBlobMissing>();
        (await Blobs.ReadVerifiedAsync(replacement.Candidate, Token)).IsSuccess.Should().BeTrue();
        (await Store.FindPendingAsync(_key, Token)).Should().Be(replacement);
    }

    [Fact]
    public async Task ReadVerified_CommittedContentDamagedOrMissing_ReportsFailureWithoutRepair()
    {
        var write = await ReserveAsync(_key, Token);
        var id = write.Candidate.BlobId;
        await Blobs.InsertIfAbsentAsync(id, Pdf, Token);
        _clock.Now = write.ExpiresAt;
        await Task.WhenAll(SweepAsync(Token), SweepAsync(Token));
        await AssertPublishedAsync(write, Token);
        var key = new BsonDocument("_id", new BsonBinaryData(id, GuidRepresentation.Standard));
        foreach (var content in new BsonValue[] { new BsonBinaryData(Changed), new BsonBinaryData([1]), "damaged" })
        {
            await Collection.UpdateOneAsync(key, Builders<BsonDocument>.Update.Set("pdf", content), cancellationToken: Token);
            (await Blobs.ReadVerifiedAsync(write.Candidate, Token)).Error.Should().BeOfType<DocumentIntegrityFailure>();
        }

        await Collection.DeleteOneAsync(key, Token);
        await SweepAsync(Token);
        (await Blobs.ReadVerifiedAsync(write.Candidate, Token)).Error.Should().BeOfType<DocumentBlobMissing>();
        await AssertPublishedAsync(write, Token);
    }

    [Fact]
    public async Task Blob_SizeLimit_AcceptsExactlyFifteenMiBAndRejectsInvalidSizes()
    {
        var id = Guid.NewGuid();
        var bytes = new byte[BlobIntegrity.MaximumBytes + 1];
        await Blobs.InsertIfAbsentAsync(id, bytes.AsMemory(1), Token);
        (await Blobs.ReadAsync(id, Token)).Value.Length.Should().Be(15_728_640);
        Func<Task> oversized = () => Blobs.InsertIfAbsentAsync(Guid.NewGuid(), bytes, Token);
        Func<Task> empty = () => Blobs.InsertIfAbsentAsync(Guid.NewGuid(), ReadOnlyMemory<byte>.Empty, Token);
        await oversized.Should().ThrowAsync<ArgumentOutOfRangeException>();
        await empty.Should().ThrowAsync<ArgumentOutOfRangeException>();
        var key = new BsonDocument("_id", new BsonBinaryData(id, GuidRepresentation.Standard));
        await Collection.UpdateOneAsync(key, Builders<BsonDocument>.Update.Set("pdf", new BsonBinaryData(bytes)),
            cancellationToken: Token);
        (await Blobs.ReadAsync(id, Token)).Error.Should().BeOfType<DocumentIntegrityFailure>();
    }

    [Fact]
    public async Task ListCommitted_EqualTimesAndFullPage_UsesSqlOrderingAndOffset()
    {
        var other = Candidate(_key) with { LoanReference = Guid.NewGuid() };
        var data = Enumerable.Range(0, 200).Select(_ => Candidate(_key)).ToArray();
        data[0] = data[0] with { GeneratedAt = _clock.Now.PlusTicks(1) };
        await using var db = new DocumentsDbContext(_options);
        db.Documents.AddRange(data.Append(other).Select(item =>
            DocumentFields.Copy(item, new DocumentRow { MongoBlobId = Guid.NewGuid() })));
        await db.SaveChangesAsync(Token);
        var expected = data.OrderByDescending(item => item.GeneratedAt).ThenBy(item => new SqlGuid(item.Id.Value)).ToArray();
        (await Store.ListCommittedAsync(_loan, 101, 0, Token)).Should().Equal(expected.Take(101));
        (await Store.ListCommittedAsync(_loan, 101, 100, Token)).Should().Equal(expected.Skip(100));
        (await Store.ListCommittedAsync(_loan, 101, 201, Token)).Should().BeEmpty();
    }
}
