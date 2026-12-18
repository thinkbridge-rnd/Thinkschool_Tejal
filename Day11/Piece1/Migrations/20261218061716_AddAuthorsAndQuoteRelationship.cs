using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QuotesApi.Migrations;

/// <summary>
/// Normalises the Week-1 Quotes.Author string into an Authors table.
/// Hand-edited: EF scaffolded this as RenameColumn(Author -> CreatedAt), which
/// would have put author names into the date column. Instead, existing rows are
/// preserved: every distinct Quotes.Author becomes an Authors row and each quote
/// is linked to it before the old column is dropped.
/// </summary>
public partial class _20261218061716_AddAuthorsAndQuoteRelationship : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // 1. Additive: new Authors table.
        migrationBuilder.CreateTable(
            name: "Authors",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                Name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                Country = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Authors", x => x.Id);
            });

        // 2. Additive: new Quotes columns.
        migrationBuilder.AddColumn<int>(
            name: "AuthorId",
            table: "Quotes",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<DateTime>(
            name: "CreatedAt",
            table: "Quotes",
            type: "TEXT",
            nullable: false,
            defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

        // 3. Data: carry existing Week-1 rows across.
        migrationBuilder.Sql(
            """
            INSERT INTO "Authors" ("Name", "Country")
            SELECT DISTINCT "Author", 'Unknown' FROM "Quotes";
            """);

        migrationBuilder.Sql(
            """
            UPDATE "Quotes"
            SET "AuthorId"  = (SELECT a."Id" FROM "Authors" a WHERE a."Name" = "Quotes"."Author"),
                "CreatedAt" = strftime('%Y-%m-%d %H:%M:%S', 'now');
            """);

        // 4. Remove the old string column only after its data has been copied.
        migrationBuilder.DropColumn(
            name: "Author",
            table: "Quotes");

        // 5. Relationship.
        migrationBuilder.CreateIndex(
            name: "IX_Quotes_AuthorId",
            table: "Quotes",
            column: "AuthorId");

        migrationBuilder.AddForeignKey(
            name: "FK_Quotes_Authors_AuthorId",
            table: "Quotes",
            column: "AuthorId",
            principalTable: "Authors",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Explicit SQLite rebuild back to the Week-1 shape (Id, Author, Text).
        // Done in raw SQL because EF's automatic SQLite rebuild runs last,
        // after DropTable("Authors"), which would violate the foreign key.
        migrationBuilder.Sql(
            """
            CREATE TABLE "ef_temp_Quotes" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_Quotes" PRIMARY KEY AUTOINCREMENT,
                "Author" TEXT NOT NULL,
                "Text" TEXT NOT NULL
            );

            INSERT INTO "ef_temp_Quotes" ("Id", "Author", "Text")
            SELECT q."Id", a."Name", q."Text"
            FROM "Quotes" q
            JOIN "Authors" a ON a."Id" = q."AuthorId";

            DROP TABLE "Quotes";

            ALTER TABLE "ef_temp_Quotes" RENAME TO "Quotes";

            DROP TABLE "Authors";
            """);
    }
}
