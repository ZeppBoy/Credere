using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Credere.Modules.Documents.Infrastructure;

internal sealed class DocumentsDbContextFactory : IDesignTimeDbContextFactory<DocumentsDbContext>
{
    /// <inheritdoc />
    public DocumentsDbContext CreateDbContext(string[] args) =>
        new(Options(Environment.GetEnvironmentVariable("CREDERE_DOCUMENTS_CONNECTION")
            ?? "Server=localhost,1433;Database=Credere;Integrated Security=true"));

    internal static DbContextOptions<DocumentsDbContext> Options(string connectionString) =>
        new DbContextOptionsBuilder<DocumentsDbContext>()
            .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", "documents"))
            .Options;
}
