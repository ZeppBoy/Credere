using Credere.Modules.Documents.Application.Ports;
using Credere.Modules.Documents.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NodaTime;

namespace Credere.Modules.Documents.Infrastructure;

internal sealed class DocumentsDbContext(DbContextOptions<DocumentsDbContext> options) : DbContext(options)
{
    internal DbSet<DocumentRow> Documents => Set<DocumentRow>();
    internal DbSet<PendingRow> PendingWrites => Set<PendingRow>();
    internal DbSet<DocumentEventRow> DocumentEvents => Set<DocumentEventRow>();
    internal DbSet<RetiredBlob> RetiredBlobs => Set<RetiredBlob>();
    internal DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();
    internal DbSet<CommandReceipt> Receipts(DocumentType type) => Set<CommandReceipt>(ReceiptTable(type));

    private static string ReceiptTable(DocumentType type) => type switch
    {
        DocumentType.LoanAgreement => "CommandReceipts_GenerateLoanAgreement",
        DocumentType.AmortizationSchedule => "CommandReceipts_GenerateSchedule",
        DocumentType.PaymentReceipt => "CommandReceipts_GenerateReceipt",
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        configurationBuilder.Properties<Instant>().HaveConversion<InstantConverter>().HaveColumnType("datetime2(7)");

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("documents");
        modelBuilder.Entity<DocumentRow>(entity =>
        {
            entity.ToTable("Documents");
            ConfigureFields(entity);
            entity.HasKey(row => row.Id);
            entity.HasIndex(row => new { row.LoanReference, row.GeneratedAt, row.Id })
                .IsDescending(false, true, false);
        });
        modelBuilder.Entity<PendingRow>(entity =>
        {
            entity.ToTable("PendingWrites");
            ConfigureFields(entity);
            entity.HasKey(row => new { row.Type, row.CommandId });
            entity.HasIndex(row => row.Id).IsUnique();
            entity.HasIndex(row => row.ExpiresAt);
        });
        modelBuilder.Entity<RetiredBlob>(entity =>
        {
            entity.ToTable("RetiredBlobs");
            entity.HasKey(row => row.BlobId);
            entity.Property(row => row.BlobId).ValueGeneratedNever();
        });
        modelBuilder.Entity<DocumentEventRow>(entity =>
        {
            entity.ToTable("DocumentEvents");
            entity.Property(row => row.Id).ValueGeneratedNever();
            entity.Property(row => row.Type).HasMaxLength(100).IsUnicode(false);
            entity.HasIndex(row => new { row.StreamId, row.StreamVersion }).IsUnique();
            entity.HasOne<DocumentRow>().WithMany().HasForeignKey(row => row.StreamId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<OutboxMessage>(entity =>
        {
            entity.ToTable("Outbox");
            entity.Property(row => row.Id).ValueGeneratedNever();
            entity.Property(row => row.Type).HasMaxLength(100).IsUnicode(false);
            entity.Property(row => row.LastError).HasMaxLength(2000);
            entity.HasIndex(row => row.OccurredAt).HasFilter("[DispatchedAt] IS NULL");
        });
        foreach (var type in Enum.GetValues<DocumentType>())
        {
            var table = ReceiptTable(type);
            modelBuilder.SharedTypeEntity<CommandReceipt>(table, entity =>
            {
                entity.ToTable(table);
                entity.HasKey(row => row.CommandId);
                entity.Property(row => row.CommandId).ValueGeneratedNever();
            });
        }
    }

    private static void ConfigureFields<T>(EntityTypeBuilder<T> entity) where T : DocumentFields
    {
        entity.Property(row => row.Id).ValueGeneratedNever();
        entity.Property(row => row.Type).HasConversion<string>().IsUnicode(false).HasMaxLength(32);
        entity.Property(row => row.ContentHash).HasMaxLength(64).IsUnicode(false);
        entity.Property(row => row.RowVersion).IsRowVersion().HasConversion<byte[]>();
        entity.HasIndex(row => row.MongoBlobId).IsUnique();
    }
}
