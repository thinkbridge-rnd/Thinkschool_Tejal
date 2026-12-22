using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Piece2.Migrations;

/// <inheritdoc />
public partial class _20261214092020_AddQuoteTagAndCategory : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Category",
            table: "Quotes",
            type: "TEXT",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Tag",
            table: "Quotes",
            type: "TEXT",
            maxLength: 50,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Category",
            table: "Quotes");

        migrationBuilder.DropColumn(
            name: "Tag",
            table: "Quotes");
    }
}
