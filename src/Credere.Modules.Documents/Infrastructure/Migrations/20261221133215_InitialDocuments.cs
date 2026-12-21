using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Credere.Modules.Documents.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialDocuments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "documents");

            migrationBuilder.CreateTable(
                name: "CommandReceipts_GenerateLoanAgreement",
                schema: "documents",
                columns: table => new
                {
                    CommandId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReceivedAt = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                    OutcomeJson = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommandReceipts_GenerateLoanAgreement", x => x.CommandId);
                });

            migrationBuilder.CreateTable(
                name: "CommandReceipts_GenerateReceipt",
                schema: "documents",
                columns: table => new
                {
                    CommandId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReceivedAt = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                    OutcomeJson = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommandReceipts_GenerateReceipt", x => x.CommandId);
                });

            migrationBuilder.CreateTable(
                name: "CommandReceipts_GenerateSchedule",
                schema: "documents",
                columns: table => new
                {
                    CommandId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReceivedAt = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                    OutcomeJson = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommandReceipts_GenerateSchedule", x => x.CommandId);
                });

            migrationBuilder.CreateTable(
                name: "Documents",
                schema: "documents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LoanReference = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PaymentReference = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Type = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false),
                    ContentHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    ByteLength = table.Column<long>(type: "bigint", nullable: false),
                    GeneratedAt = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                    GeneratedByCorrelationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchemaVersion = table.Column<int>(type: "int", nullable: false),
                    MongoBlobId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Documents", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Outbox",
                schema: "documents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OccurredAt = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                    Type = table.Column<string>(type: "varchar(100)", unicode: false, maxLength: 100, nullable: false),
                    EventVersion = table.Column<int>(type: "int", nullable: false),
                    PayloadJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    DispatchedAt = table.Column<DateTime>(type: "datetime2(7)", nullable: true),
                    AttemptCount = table.Column<int>(type: "int", nullable: false),
                    LastError = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Outbox", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PendingWrites",
                schema: "documents",
                columns: table => new
                {
                    Type = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false),
                    CommandId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CultureName = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    InputFingerprint = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    OwnerToken = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LoanReference = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PaymentReference = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ContentHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    ByteLength = table.Column<long>(type: "bigint", nullable: false),
                    GeneratedAt = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                    GeneratedByCorrelationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SchemaVersion = table.Column<int>(type: "int", nullable: false),
                    MongoBlobId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PendingWrites", x => new { x.Type, x.CommandId });
                });

            migrationBuilder.CreateTable(
                name: "RetiredBlobs",
                schema: "documents",
                columns: table => new
                {
                    BlobId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RetiredBlobs", x => x.BlobId);
                });

            migrationBuilder.CreateTable(
                name: "DocumentEvents",
                schema: "documents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StreamId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StreamVersion = table.Column<long>(type: "bigint", nullable: false),
                    Type = table.Column<string>(type: "varchar(100)", unicode: false, maxLength: 100, nullable: false),
                    EventVersion = table.Column<int>(type: "int", nullable: false),
                    PayloadJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    OccurredAt = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                    RecordedAt = table.Column<DateTime>(type: "datetime2(7)", nullable: false),
                    CorrelationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CommandId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DocumentEvents_Documents_StreamId",
                        column: x => x.StreamId,
                        principalSchema: "documents",
                        principalTable: "Documents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DocumentEvents_StreamId_StreamVersion",
                schema: "documents",
                table: "DocumentEvents",
                columns: new[] { "StreamId", "StreamVersion" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Documents_LoanReference_GeneratedAt_Id",
                schema: "documents",
                table: "Documents",
                columns: new[] { "LoanReference", "GeneratedAt", "Id" },
                descending: new[] { false, true, false });

            migrationBuilder.CreateIndex(
                name: "IX_Documents_MongoBlobId",
                schema: "documents",
                table: "Documents",
                column: "MongoBlobId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Outbox_OccurredAt",
                schema: "documents",
                table: "Outbox",
                column: "OccurredAt",
                filter: "[DispatchedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PendingWrites_ExpiresAt",
                schema: "documents",
                table: "PendingWrites",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_PendingWrites_Id",
                schema: "documents",
                table: "PendingWrites",
                column: "Id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PendingWrites_MongoBlobId",
                schema: "documents",
                table: "PendingWrites",
                column: "MongoBlobId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CommandReceipts_GenerateLoanAgreement",
                schema: "documents");

            migrationBuilder.DropTable(
                name: "CommandReceipts_GenerateReceipt",
                schema: "documents");

            migrationBuilder.DropTable(
                name: "CommandReceipts_GenerateSchedule",
                schema: "documents");

            migrationBuilder.DropTable(
                name: "DocumentEvents",
                schema: "documents");

            migrationBuilder.DropTable(
                name: "Outbox",
                schema: "documents");

            migrationBuilder.DropTable(
                name: "PendingWrites",
                schema: "documents");

            migrationBuilder.DropTable(
                name: "RetiredBlobs",
                schema: "documents");

            migrationBuilder.DropTable(
                name: "Documents",
                schema: "documents");
        }
    }
}
