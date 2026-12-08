using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QuotesApi.Migrations;

/// <inheritdoc />
public partial class _20261208031700_AddCollectionsAndGuidQuoteIds : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Preserve existing rows with a deterministic mapping from each legacy integer ID.
        migrationBuilder.Sql("""
            ALTER TABLE "Quotes" RENAME TO "Quotes_Legacy";
            CREATE TABLE "Quotes" (
                "Id" TEXT NOT NULL CONSTRAINT "PK_Quotes" PRIMARY KEY,
                "Author" TEXT NOT NULL,
                "Text" TEXT NOT NULL
            );
            INSERT INTO "Quotes" ("Id", "Author", "Text")
            SELECT printf('00000000-0000-0000-0000-%012X', "Id" & 4294967295), "Author", "Text"
            FROM "Quotes_Legacy";
            DROP TABLE "Quotes_Legacy";
            """);

        migrationBuilder.CreateTable(
            name: "Collections",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                OwnerId = table.Column<Guid>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Collections", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "CollectionItems",
            columns: table => new
            {
                QuoteId = table.Column<Guid>(type: "TEXT", nullable: false),
                CollectionId = table.Column<Guid>(type: "TEXT", nullable: false),
                AddedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CollectionItems", x => new { x.CollectionId, x.QuoteId });
                table.ForeignKey(
                    name: "FK_CollectionItems_Collections_CollectionId",
                    column: x => x.CollectionId,
                    principalTable: "Collections",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        throw new NotSupportedException(
            "This migration cannot be reversed without losing collections or Guid quote IDs. Restore a database backup instead.");
    }
}
