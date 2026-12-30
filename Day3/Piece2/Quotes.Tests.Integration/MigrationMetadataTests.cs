using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Piece2.Data;
using Piece2.Migrations.SqlServer;

namespace Quotes.Tests.Integration;

// Checks the compiled migrations and model snapshots of both providers.
// Nothing here opens a database connection, so these tests do not need Docker.
public class MigrationMetadataTests
{
    // Every SQL Server migration, in the order it must be applied.
    public static readonly string[] ExpectedSqlServerMigrations =
    [
        "20261209142728_InitialSqlServer",
        "20261214033359_AddQuoteCreatedAt",
        "20261214092029_AddQuoteTagAndCategory",
        "20261223034018_ChangeCollectionOwnerIdToOwnerKey",
        "20261225120450_AddUniqueUserEmail",
        "20261229045623_AddMessageProcessing",
        "20261230043457_AddOutboxMessages"
    ];

    [Fact]
    public void SqlServer_Migrations_AreExactlyTheExpectedListInOrder()
    {
        // Arrange
        using var db = SqlServerContext();

        // Act
        var migrations = db.Database.GetMigrations().ToList();

        // Assert
        migrations.Should().Equal(ExpectedSqlServerMigrations);
    }

    [Fact]
    public void SqlServer_Model_HasNoChangesMissingAMigration()
    {
        // Arrange
        using var db = SqlServerContext();

        // Act + Assert (MigrateAsync throws at startup when this is true)
        db.Database.HasPendingModelChanges().Should().BeFalse();
    }

    [Fact]
    public void SqlServer_QuoteCreatedAt_IsNullableDatetime2()
    {
        // Arrange
        using var db = SqlServerContext();

        // Act
        var property = db.Model.FindEntityType(typeof(Piece2.Models.Quote))!
            .FindProperty(nameof(Piece2.Models.Quote.CreatedAt))!;

        // Assert
        property.IsNullable.Should().BeTrue();
        property.GetColumnType().Should().Be("datetime2");
    }

    [Fact]
    public void Sqlite_LatestMigration_IsAddOutboxMessages_AndModelHasNoChangesMissingAMigration()
    {
        // Arrange
        using var db = new QuotesDbContext(new DbContextOptionsBuilder<QuotesDbContext>()
            .UseSqlite("Data Source=:memory:")
            .Options);

        // Act
        var migrations = db.Database.GetMigrations().ToList();

        // Assert
        migrations.Should().EndWith("20261230043458_AddOutboxMessages");
        db.Database.HasPendingModelChanges().Should().BeFalse();
    }

    [Fact]
    public void SqlServer_CollectionOwnerId_IsRequiredNvarchar200()
    {
        // Arrange
        using var db = SqlServerContext();

        // Act
        var property = db.Model.FindEntityType(typeof(Piece2.Models.Collection))!
            .FindProperty(nameof(Piece2.Models.Collection.OwnerId))!;

        // Assert: holds an owner key like Quote.CreatedBy, not a Guid.
        property.ClrType.Should().Be<string>();
        property.IsNullable.Should().BeFalse();
        property.GetColumnType().Should().Be("nvarchar(200)");
    }

    // Placeholder connection string: building the model and reading migrations never connects.
    private static QuotesDbContext SqlServerContext()
    {
        var options = new DbContextOptionsBuilder<QuotesDbContext>();
        options.UseQuotesSqlServer("Server=unused;Database=unused;TrustServerCertificate=true");
        return new QuotesDbContext(options.Options);
    }
}
