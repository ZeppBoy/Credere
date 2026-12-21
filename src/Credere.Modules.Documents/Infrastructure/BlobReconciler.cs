using Credere.Modules.Documents.Application.Ports;
using Credere.Modules.Documents.Contracts;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Credere.Modules.Documents.Infrastructure;

/// <summary>One bounded page per pass, starting immediately. Restarting replays permanent tombstones.</summary>
internal sealed partial class BlobReconciler(
    SqlGenerationStore store, IBlobStore blobs, ILogger<BlobReconciler> logger) : BackgroundService
{
    private const int PageSize = 32;
    private Guid? _cursor;

    protected override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                await ReconcileAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                SweepFailed(logger, _cursor, RecoveryFailure.Describe(ex));
            }
        }
        while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false));
    }

    internal async Task ReconcileAsync(CancellationToken cancellationToken)
    {
        var pending = await store.ClaimExpiredAsync(PageSize, cancellationToken).ConfigureAwait(false);
        foreach (var write in pending)
        {
            try
            {
                await RecoverAsync(write, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                RecoveryFailed(logger, write.Key.CommandId, RecoveryFailure.Describe(ex));
            }
        }

        var retired = await store.ReadRetiredAsync(_cursor, PageSize, cancellationToken).ConfigureAwait(false);
        foreach (var marker in retired)
        {
            try
            {
                await blobs.DeleteAsync(marker, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                CleanupFailed(logger, marker.BlobId, RecoveryFailure.Describe(ex));
            }

            _cursor = marker.BlobId;
        }

        if (retired.Count < PageSize)
        {
            _cursor = null;
        }
    }

    private async Task RecoverAsync(PendingWrite write, CancellationToken cancellationToken)
    {
        var outcome = await store.FinalizeAsync(write, cancellationToken).ConfigureAwait(false);
        if (outcome.IsSuccess)
        {
            return;
        }

        if (outcome.Error is DocumentIntegrityFailure)
        {
            var metadata = write.Candidate.Metadata;
            var replacement = await store.ReplaceBlobAsync(write, metadata.ContentHash, metadata.ByteLength,
                cancellationToken).ConfigureAwait(false);
            if (replacement.IsSuccess)
            {
                await store.ReleaseAsync(replacement.Value, cancellationToken).ConfigureAwait(false);
            }
        }
        else if (outcome.Error is DocumentBlobMissing)
        {
            await store.ReleaseAsync(write, cancellationToken).ConfigureAwait(false);
        }
    }

    [LoggerMessage(1, LogLevel.Error, "Document reconciliation failed at retirement cursor {Cursor} ({Failure}). Retrying next pass.")]
    private static partial void SweepFailed(ILogger logger, Guid? cursor, string failure);

    [LoggerMessage(2, LogLevel.Error, "Recovery failed for command {CommandId} ({Failure}). Lease will expire.")]
    private static partial void RecoveryFailed(ILogger logger, Guid commandId, string failure);

    [LoggerMessage(3, LogLevel.Error, "Cleanup failed for retired blob {BlobId} ({Failure}). Retaining marker.")]
    private static partial void CleanupFailed(ILogger logger, Guid blobId, string failure);
}
