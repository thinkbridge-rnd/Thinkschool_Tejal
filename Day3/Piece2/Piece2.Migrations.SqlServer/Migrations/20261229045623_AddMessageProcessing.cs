using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Piece2.Migrations.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261229045623_AddMessageProcessing : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ProcessedMessages",
            columns: table => new
            {
                Subscription = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                MessageId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                ProcessedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProcessedMessages", x => new { x.Subscription, x.MessageId });
            });

        migrationBuilder.CreateTable(
            name: "QuoteAuditEntries",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                QuoteId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Author = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_QuoteAuditEntries", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "QuoteNotifications",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                QuoteId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Text = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_QuoteNotifications", x => x.Id);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ProcessedMessages");

        migrationBuilder.DropTable(
            name: "QuoteAuditEntries");

        migrationBuilder.DropTable(
            name: "QuoteNotifications");
    }
}
