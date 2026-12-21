using Microsoft.Data.SqlClient;
using MongoDB.Driver;

namespace Credere.Modules.Documents.Infrastructure;

internal static class RecoveryFailure
{
    // EF can wrap provider failures. Only retain the exception category and numeric provider
    // diagnostics. Driver messages, commands and connection details can contain customer data.
    internal static string Describe(Exception failure)
    {
        for (var cause = failure; cause is not null; cause = cause.InnerException)
        {
            switch (cause)
            {
                case SqlException sql:
                    return FormattableString.Invariant($"SqlException {sql.Number}, state {sql.State}, class {sql.Class}");
                case MongoWriteException { WriteError: { } error }:
                    return FormattableString.Invariant($"MongoWriteException {error.Code}");
                case MongoCommandException command:
                    return FormattableString.Invariant($"MongoCommandException {command.Code}");
            }
        }

        return failure.GetType().Name;
    }
}
