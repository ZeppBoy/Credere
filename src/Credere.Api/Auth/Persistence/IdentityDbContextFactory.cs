using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Credere.Api.Auth.Persistence;

/// <summary>
/// Lets <c>dotnet ef</c> create the context without starting the host. The connection string is only used to
/// pick the SQL Server provider, because migrations are generated without connecting.
/// </summary>
internal sealed class IdentityDbContextFactory : IDesignTimeDbContextFactory<IdentityDbContext>
{
    public IdentityDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<IdentityDbContext>();
        IdentityStore.Configure(options, "Server=localhost,1433;Database=Credere;Integrated Security=false");
        return new IdentityDbContext(options.Options);
    }
}
