using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Credere.Modules.Documents.Tests.Infrastructure;

// Exercise a real transaction on either side of COMMIT. The interceptor never supplies a query result.
internal sealed class CommitFault(bool afterCommit) : DbTransactionInterceptor
{
    public override ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
        TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default) =>
        afterCommit ? new(result) : throw new IOException("Before commit");

    public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
        CancellationToken cancellationToken = default) =>
        afterCommit ? throw new IOException("Lost acknowledgement") : Task.CompletedTask;
}
