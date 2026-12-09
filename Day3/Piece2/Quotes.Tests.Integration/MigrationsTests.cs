using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Quotes.Tests.Integration.Infrastructure;

namespace Quotes.Tests.Integration;

[Collection(SqlServerCollection.Name)]
public class MigrationsTests(SqlServerContainerFixture sqlServer)
{
    [Fact]
    public async Task Startup_FreshSqlServerDatabase_AppliesEveryMigrationAndLeavesNonePending()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient(); // starts the app, which runs the migrations

        // Act
        var (provider, database, all, applied, pending) = await factory.WithDbAsync(async db => (
            db.Database.ProviderName,
            db.Database.GetDbConnection().Database,
            db.Database.GetMigrations().ToList(),
            (await db.Database.GetAppliedMigrationsAsync()).ToList(),
            (await db.Database.GetPendingMigrationsAsync()).ToList()));

        // Assert
        provider.Should().Be("Microsoft.EntityFrameworkCore.SqlServer");
        database.Should().Be(factory.DatabaseName);
        all.Should().ContainSingle().Which.Should().EndWith("_InitialSqlServer");
        applied.Should().Equal(all);
        pending.Should().BeEmpty();
    }

    [Fact]
    public async Task Startup_MigratedSchema_SupportsEveryTableTheApiUses()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();

        // Act: the seeder writes Users + UserPermissions; login writes RefreshTokens;
        // the quote and collection calls write Quotes, Collections and CollectionItems.
        await factory.SeedUsersAsync();
        var tokens = await client.LoginAsync(Accounts.Creator);
        var quote = await client.CreateQuoteAsync(tokens.AccessToken);
        var collection = await client.SendAsync(HttpMethod.Post, "/api/collections",
            tokens.AccessToken, new { name = "Schema check", ownerId = Guid.NewGuid() });
        var collectionId = (await collection.Content.ReadFromJsonAsync<CollectionDto>())!.Id;
        var addItem = await client.SendAsync(HttpMethod.Post,
            $"/api/collections/{collectionId}/items", tokens.AccessToken, new { quoteId = quote.Id });

        // Assert
        addItem.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var counts = await factory.WithDbAsync(async db => new[]
        {
            await db.Users.CountAsync(),
            await db.RefreshTokens.CountAsync(),
            await db.Quotes.CountAsync(),
            await db.Collections.CountAsync()
        });
        counts.Should().Equal(4, 1, 1, 1);
    }

    [Fact]
    public async Task Factories_CreatedSideBySide_DoNotShareDatabaseState()
    {
        // Arrange
        await using var first = new QuotesApiFactory(sqlServer);
        await using var second = new QuotesApiFactory(sqlServer);
        using var firstClient = first.CreateClient();
        using var secondClient = second.CreateClient();
        await first.SeedUsersAsync();

        // Act
        var firstUsers = await first.WithDbAsync(db => db.Users.CountAsync());
        var secondUsers = await second.WithDbAsync(db => db.Users.CountAsync());

        // Assert
        first.DatabaseName.Should().NotBe(second.DatabaseName);
        firstUsers.Should().Be(4);
        secondUsers.Should().Be(0);
    }

    [Fact]
    public async Task Factory_Disposed_DropsItsDatabase()
    {
        // Arrange
        var factory = new QuotesApiFactory(sqlServer);
        var databaseName = factory.DatabaseName;
        bool existedWhileRunning;
        try
        {
            using (factory.CreateClient()) { }
            existedWhileRunning = await DatabaseExistsAsync(databaseName);
        }
        finally
        {
            // Act (in finally, so the database is dropped even if the arrange step throws)
            await factory.DisposeAsync();
        }

        // Assert
        existedWhileRunning.Should().BeTrue();
        (await DatabaseExistsAsync(databaseName)).Should().BeFalse();
    }

    private async Task<bool> DatabaseExistsAsync(string databaseName)
    {
        await using var connection = new SqlConnection(sqlServer.ServerConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(
            "SELECT COUNT(*) FROM sys.databases WHERE name = @name", connection);
        command.Parameters.AddWithValue("@name", databaseName);
        return (int)(await command.ExecuteScalarAsync())! == 1;
    }
}
