using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Quotes.Tests.Integration.Infrastructure;

namespace Quotes.Tests.Integration;

public class MigrationsTests
{
    [Fact]
    public async Task Startup_FreshInMemoryDatabase_AppliesEveryMigrationAndLeavesNonePending()
    {
        // Arrange
        await using var factory = new QuotesApiFactory();
        using var client = factory.CreateClient(); // starts the app, which runs the migrations

        // Act
        var (all, applied, pending, connectionString) = await factory.WithDbAsync(async db => (
            db.Database.GetMigrations().ToList(),
            (await db.Database.GetAppliedMigrationsAsync()).ToList(),
            (await db.Database.GetPendingMigrationsAsync()).ToList(),
            db.Database.GetConnectionString()));

        // Assert
        connectionString.Should().Be("DataSource=:memory:");
        all.Should().HaveCount(8).And.Contain("20261209102925_AddQuoteCreatedBy");
        applied.Should().Equal(all);
        pending.Should().BeEmpty();
    }

    [Fact]
    public async Task Startup_MigratedSchema_SupportsEveryTableTheApiUses()
    {
        // Arrange
        await using var factory = new QuotesApiFactory();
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
        await using var first = new QuotesApiFactory();
        await using var second = new QuotesApiFactory();
        using var firstClient = first.CreateClient();
        using var secondClient = second.CreateClient();
        await first.SeedUsersAsync();

        // Act
        var firstUsers = await first.WithDbAsync(db => db.Users.CountAsync());
        var secondUsers = await second.WithDbAsync(db => db.Users.CountAsync());

        // Assert
        firstUsers.Should().Be(4);
        secondUsers.Should().Be(0);
    }
}
