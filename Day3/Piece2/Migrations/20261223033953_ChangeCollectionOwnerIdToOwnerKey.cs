using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Piece2.Migrations;

/// <inheritdoc />
public partial class _20261223033953_ChangeCollectionOwnerIdToOwnerKey : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Collections.OwnerId changed from Guid to an owner key string ("internal:{sub}" / "entra:{oid}").
        // SQLite already stores it as TEXT NOT NULL and does not enforce lengths, so the column needs
        // no change and existing rows are kept as they are. This migration only moves the model snapshot.
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Nothing to undo: Up made no schema change.
    }
}
