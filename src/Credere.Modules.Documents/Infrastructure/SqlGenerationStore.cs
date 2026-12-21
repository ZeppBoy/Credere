using System.Text.Json;
using Credere.Core.Results;
using Credere.Modules.Documents.Application.Ports;
using Credere.Modules.Documents.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Credere.Modules.Documents.Infrastructure;

internal sealed class SqlGenerationStore(
    DbContextOptions<DocumentsDbContext> options, IClock clock, IBlobStore blobs) : IGenerationStore
{
    private static readonly Duration Lease = Duration.FromMinutes(2);

    public async Task<DocumentId?> FindReceiptAsync(GenerationKey key, CancellationToken cancellationToken)
    {
        await using var db = new DocumentsDbContext(options);
        return await ReceiptAsync(db, key, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<DocumentId?> ReceiptAsync(
        DocumentsDbContext db, GenerationKey key, CancellationToken cancellationToken)
    {
        var json = await db.Receipts(key.Type).AsNoTracking().Where(row => row.CommandId == key.CommandId)
            .Select(row => row.OutcomeJson).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return json is null ? null : new DocumentId(JsonSerializer.Deserialize<Guid>(json));
    }

    public async Task<PendingWrite?> FindPendingAsync(GenerationKey key, CancellationToken cancellationToken)
    {
        await using var db = new DocumentsDbContext(options);
        var row = await db.PendingWrites.AsNoTracking().SingleOrDefaultAsync(
            item => item.Type == key.Type && item.CommandId == key.CommandId, cancellationToken).ConfigureAwait(false);
        return row?.Snapshot();
    }

    // A range lock on a missing row also locks unrelated commands in the same index gap.
    // Serialize this handler and command until transaction end, even when there is no row yet.
    // Keep the update lock on existing rows to coordinate with the expired-lease scanner.
    internal static async Task<PendingRow?> LockAsync(
        DocumentsDbContext db, GenerationKey key, CancellationToken cancellationToken)
    {
        var resource = $"documents.PendingWrites/{key.Type}/{key.CommandId:N}";
        await db.Database.ExecuteSqlAsync($"""
            DECLARE @status int;
            EXEC @status = sys.sp_getapplock @Resource = {resource},
                @LockMode = 'Exclusive', @LockOwner = 'Transaction';
            IF @status < 0 THROW 51000, 'Document reservation lock unavailable.', 1;
            """, cancellationToken).ConfigureAwait(false);

        return await db.PendingWrites.FromSql($"SELECT * FROM [documents].[PendingWrites] WITH (UPDLOCK, FORCESEEK)")
            .SingleOrDefaultAsync(row => row.Type == key.Type && row.CommandId == key.CommandId, cancellationToken)
            .ConfigureAwait(false);
    }

    private static void Renew(PendingRow row, Instant now)
    {
        row.OwnerToken = Guid.NewGuid();
        row.ExpiresAt = Instant.FromUnixTimeTicks((now + Lease).ToUnixTimeTicks());
    }

    private static bool Owns(PendingRow? row, PendingWrite owned, Instant now) =>
        row is not null && row.ExpiresAt > now && row.Snapshot() == owned;

    private static Result<T, DomainError> Conflict<T>(GenerationKey key) =>
        Result<T, DomainError>.Failure(new ConcurrencyConflict("DocumentGeneration", key.CommandId));

    public async Task<Result<GenerationReservation, DomainError>> ReserveAsync(
        GenerationKey key, DocumentMetadata candidate, string cultureName, string inputFingerprint,
        CancellationToken cancellationToken)
    {
        if (key.Type != candidate.Type)
        {
            throw new ArgumentException("Handler must match the candidate.", nameof(candidate));
        }

        await using var db = new DocumentsDbContext(options);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var row = await LockAsync(db, key, cancellationToken).ConfigureAwait(false);
        var receipt = await ReceiptAsync(db, key, cancellationToken).ConfigureAwait(false);
        if (receipt is { } completed)
        {
            return Result<GenerationReservation, DomainError>.Success(new GenerationReservation.Completed(completed));
        }

        var now = clock.GetCurrentInstant();
        if (row is null)
        {
            row = DocumentFields.Copy(candidate, new PendingRow
            {
                CommandId = key.CommandId,
                CultureName = cultureName,
                InputFingerprint = inputFingerprint,
                MongoBlobId = Guid.NewGuid(),
            });
            // Return exactly the precision persisted by datetime2(7), even for a sub-tick input.
            row.GeneratedAt = Instant.FromUnixTimeTicks(row.GeneratedAt.ToUnixTimeTicks());
            db.PendingWrites.Add(row);
        }
        else if (row.InputFingerprint != inputFingerprint)
        {
            return Result<GenerationReservation, DomainError>.Failure(
                new ConflictingTerms("This pending generation has different inputs."));
        }
        else if (row.ExpiresAt > now)
        {
            return Conflict<GenerationReservation>(key);
        }

        Renew(row, now);
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict<GenerationReservation>(key);
        }

        return Result<GenerationReservation, DomainError>.Success(new GenerationReservation.Acquired(row.Snapshot()));
    }

    public async Task<Result<PendingWrite, DomainError>> ReplaceBlobAsync(
        PendingWrite owned, string contentHash, long byteLength, CancellationToken cancellationToken)
    {
        await using var db = new DocumentsDbContext(options);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var row = await LockAsync(db, owned.Key, cancellationToken).ConfigureAwait(false);
        var now = clock.GetCurrentInstant();
        if (row is null || !Owns(row, owned, now))
        {
            return Conflict<PendingWrite>(owned.Key);
        }

        db.RetiredBlobs.Add(new RetiredBlob(row.MongoBlobId));
        row.MongoBlobId = Guid.NewGuid();
        row.ContentHash = contentHash;
        row.ByteLength = byteLength;
        Renew(row, now);
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict<PendingWrite>(owned.Key);
        }

        return Result<PendingWrite, DomainError>.Success(row.Snapshot());
    }

    public async Task<Result<DocumentId, DomainError>> FinalizeAsync(
        PendingWrite owned, CancellationToken cancellationToken)
    {
        var receipt = await FindReceiptAsync(owned.Key, cancellationToken).ConfigureAwait(false);
        if (receipt.HasValue)
        {
            return Result<DocumentId, DomainError>.Success(receipt.Value);
        }

        var verified = await blobs.ReadVerifiedAsync(owned.Candidate, cancellationToken).ConfigureAwait(false);
        if (!verified.IsSuccess)
        {
            return Result<DocumentId, DomainError>.Failure(verified.Error);
        }

        try
        {
            return await PublishAsync(owned, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is SqlException or DbUpdateException or TimeoutException or IOException)
        {
            // PublishAsync has disposed its transaction. Resolve a lost commit response on a fresh connection.
            var committed = await FindReceiptAsync(owned.Key, cancellationToken).ConfigureAwait(false);
            if (committed.HasValue)
            {
                return Result<DocumentId, DomainError>.Success(committed.Value);
            }

            if (ex is DbUpdateConcurrencyException)
            {
                return Conflict<DocumentId>(owned.Key);
            }

            throw;
        }
    }

    private async Task<Result<DocumentId, DomainError>> PublishAsync(
        PendingWrite owned, CancellationToken cancellationToken)
    {
        await using var db = new DocumentsDbContext(options);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var row = await LockAsync(db, owned.Key, cancellationToken).ConfigureAwait(false);
        var now = clock.GetCurrentInstant();
        if (row is null || !Owns(row, owned, now))
        {
            var committed = await ReceiptAsync(db, owned.Key, cancellationToken).ConfigureAwait(false);
            return committed.HasValue ? Result<DocumentId, DomainError>.Success(committed.Value)
                : Conflict<DocumentId>(owned.Key);
        }

        Publication.Stage(db, row, now);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return Result<DocumentId, DomainError>.Success(new DocumentId(row.Id));
    }

    public async Task<IReadOnlyList<PendingWrite>> ClaimExpiredAsync(int limit, CancellationToken cancellationToken)
    {
        await using var db = new DocumentsDbContext(options);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var now = clock.GetCurrentInstant();
        var rows = await db.PendingWrites.FromSql($"SELECT * FROM [documents].[PendingWrites] WITH (UPDLOCK)")
            .Where(row => row.ExpiresAt <= now).OrderBy(row => row.ExpiresAt).ThenBy(row => row.CommandId)
            .ThenBy(row => row.Type).Take(limit).ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var row in rows)
        {
            Renew(row, now);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return rows.ConvertAll(row => row.Snapshot());
    }

    // A sweep cannot render missing bytes. Return ownership immediately for a command retry,
    // but move this row behind older work and never shorten a successor's lease.
    internal async Task ReleaseAsync(PendingWrite owned, CancellationToken cancellationToken)
    {
        await using var db = new DocumentsDbContext(options);
        var now = clock.GetCurrentInstant();
        await db.PendingWrites.Where(row => row.Type == owned.Key.Type && row.CommandId == owned.Key.CommandId &&
            row.OwnerToken == owned.OwnerToken && row.RowVersion == owned.RowVersion)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.ExpiresAt, now), cancellationToken)
            .ConfigureAwait(false);
    }

    internal static IQueryable<RetiredBlob> EligibleRetirements(DocumentsDbContext db) =>
        db.RetiredBlobs.AsNoTracking().Where(retired =>
            !db.PendingWrites.Any(row => row.MongoBlobId == retired.BlobId) &&
            !db.Documents.Any(row => row.MongoBlobId == retired.BlobId));

    public async Task<IReadOnlyList<RetiredBlob>> ReadRetiredAsync(
        Guid? afterBlobId, int limit, CancellationToken cancellationToken)
    {
        await using var db = new DocumentsDbContext(options);
        var query = EligibleRetirements(db);
        if (afterBlobId.HasValue)
        {
            query = query.Where(row => row.BlobId.CompareTo(afterBlobId.Value) > 0);
        }

        return await query.OrderBy(row => row.BlobId).Take(limit)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<StoredDocument?> FindCommittedAsync(DocumentId id, CancellationToken cancellationToken)
    {
        await using var db = new DocumentsDbContext(options);
        return await db.Documents.AsNoTracking().Where(row => row.Id == id.Value)
            .Select(row => row.Stored()).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<DocumentMetadata>> ListCommittedAsync(
        Guid loanReference, int limit, int offset, CancellationToken cancellationToken)
    {
        await using var db = new DocumentsDbContext(options);
        return await db.Documents.AsNoTracking().Where(row => row.LoanReference == loanReference)
            .OrderByDescending(row => row.GeneratedAt).ThenBy(row => row.Id).Skip(offset).Take(limit)
            .Select(row => new DocumentMetadata(new DocumentId(row.Id), row.LoanReference, row.PaymentReference,
                row.Type, row.ContentHash, row.ByteLength, row.GeneratedAt, row.GeneratedByCorrelationId, row.SchemaVersion))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }
}
