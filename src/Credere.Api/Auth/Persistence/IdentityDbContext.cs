using Microsoft.EntityFrameworkCore;

namespace Credere.Api.Auth.Persistence;

/// <summary>
/// The host-owned <c>identity</c> schema: OpenIddict's applications, authorizations and tokens.
/// It holds no business data and no module references it (ADR-0014).
/// </summary>
public sealed class IdentityDbContext(DbContextOptions<IdentityDbContext> options) : DbContext(options)
{
    /// <summary>The SQL Server schema of the identity store.</summary>
    public const string Schema = "identity";

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.UseOpenIddict();
    }
}
