using System.Security.Cryptography;
using Credere.Core.Results;
using Credere.Modules.Documents.Application.Ports;
using Credere.Modules.Documents.Contracts;

namespace Credere.Modules.Documents.Infrastructure;

internal static class BlobIntegrity
{
    internal const int MaximumBytes = 15 * 1024 * 1024;

    internal static async Task<Result<ReadOnlyMemory<byte>, DomainError>> ReadVerifiedAsync(
        this IBlobStore blobs, StoredDocument document, CancellationToken cancellationToken)
    {
        var read = await blobs.ReadAsync(document.BlobId, cancellationToken).ConfigureAwait(false);
        if (!read.IsSuccess)
        {
            return read;
        }

        var bytes = read.Value;
        var expected = document.Metadata;
        if (bytes.Length is <= 0 or > MaximumBytes || bytes.Length != expected.ByteLength ||
            Convert.ToHexStringLower(SHA256.HashData(bytes.Span)) != expected.ContentHash)
        {
            return Result<ReadOnlyMemory<byte>, DomainError>.Failure(new DocumentIntegrityFailure());
        }

        return read;
    }
}
