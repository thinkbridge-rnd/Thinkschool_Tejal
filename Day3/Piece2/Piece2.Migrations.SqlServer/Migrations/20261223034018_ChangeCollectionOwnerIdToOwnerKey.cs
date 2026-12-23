using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Piece2.Migrations.SqlServer.Migrations;

/// <inheritdoc />
public partial class _20261223034018_ChangeCollectionOwnerIdToOwnerKey : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Collections.OwnerId now holds an owner key ("internal:{sub}" / "entra:{oid}") instead of a Guid.
        // ALTER COLUMN converts in place: existing rows keep their Guid as 36-character text, nothing is lost.
        migrationBuilder.AlterColumn<string>(
            name: "OwnerId",
            table: "Collections",
            type: "nvarchar(200)",
            maxLength: 200,
            nullable: false,
            oldClrType: typeof(Guid),
            oldType: "uniqueidentifier");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Only succeeds while every OwnerId is still a Guid; owner keys cannot be converted back.
        migrationBuilder.AlterColumn<Guid>(
            name: "OwnerId",
            table: "Collections",
            type: "uniqueidentifier",
            nullable: false,
            oldClrType: typeof(string),
            oldType: "nvarchar(200)",
            oldMaxLength: 200);
    }
}
