using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Piece2.Migrations;

/// <inheritdoc />
public partial class _20261229045612_AddMessageProcessing : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ProcessedMessages",
            columns: table => new
            {
                Subscription = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                MessageId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                ProcessedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProcessedMessages", x => new { x.Subscription, x.MessageId });
            });

        migrationBuilder.CreateTable(
            name: "QuoteAuditEntries",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                QuoteId = table.Column<Guid>(type: "TEXT", nullable: false),
                Author = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_QuoteAuditEntries", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "QuoteNotifications",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                QuoteId = table.Column<Guid>(type: "TEXT", nullable: false),
                Text = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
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
