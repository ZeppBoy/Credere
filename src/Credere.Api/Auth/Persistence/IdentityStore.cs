using Microsoft.EntityFrameworkCore;

namespace Credere.Api.Auth.Persistence;

/// <summary>The one place that configures the identity store's provider, so the host and the design-time factory agree.</summary>
internal static class IdentityStore
{
    internal static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options
            .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", IdentityDbContext.Schema))
            .UseOpenIddict();
}
