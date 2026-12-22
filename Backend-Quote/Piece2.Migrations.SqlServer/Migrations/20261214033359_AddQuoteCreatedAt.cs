using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Piece2.Migrations.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261214033359_AddQuoteCreatedAt : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "CreatedAt",
            table: "Quotes",
            type: "datetime2",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "CreatedAt",
            table: "Quotes");
    }
}
