using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Piece2.Data;
using Piece2.Models;
using Quotes.Tests.Integration.Infrastructure;

namespace Quotes.Tests.Integration;

// Account seeding on SQL Server, where the unique email index exists.
[Collection(SqlServerCollection.Name)]
public class UserSeedingTests(SqlServerContainerFixture sqlServer)
{
    private const string Admin = "admin@piece2.local";
    private const string RepositoryPassword = "Test@12345";
    private const string AdminPassword = "Admin-Only-Pass-1!";
    private const string OthersPassword = "Other-Users-Pass-2!";

    [Fact]
    public async Task Users_SameEmailInDifferentCase_IsRejectedByTheDatabase()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        await factory.SeedUsersAsync();

        // Act
        var act = () => factory.WithDbAsync(async db =>
        {
            db.Users.Add(new User("READER@piece2.local", "unused-hash"));
            return await db.SaveChangesAsync();
        });

        // Assert
        await act.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task Seeders_RunByTwoReplicasAtOnce_CreateEachAccountOnce()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        _ = factory.Services; // start the app: creates the empty schema
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SeedUser:Enabled"] = "true",
                ["SeedUser:Email"] = Admin,
                ["SeedUser:Password"] = "Admin-Only-Pass-1!",
                ["DevelopmentUsers:Enabled"] = "true",
                ["DevelopmentUsers:Password"] = "Other-Users-Pass-2!"
            })
            .Build();

        // Act: each replica has its own DbContext, as in Azure.
        await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => factory.WithDbAsync(async db =>
        {
            await ConfiguredUserSeeder.SeedAsync(
                db, configuration, NullLogger.Instance, rejectDevelopmentPassword: true);
            return await DevelopmentUserSeeder.SeedConfiguredAsync(db, configuration, NullLogger.Instance);
        }))));

        // Assert
        var users = await factory.WithDbAsync(db => db.Users.AsNoTracking().ToListAsync());
        users.Select(u => u.Email).Should().BeEquivalentTo(
            Admin, "creator@piece2.local", "reader@piece2.local", "test@piece7.local");
        users.Sum(u => u.Permissions.Count).Should().Be(3);
    }

    // On SQL Server the repository password is refused even in Development, on both seeding paths.
    [Theory]
    [InlineData(null, null)]
    [InlineData(RepositoryPassword, null)]
    [InlineData(null, RepositoryPassword)]
    [InlineData(RepositoryPassword, RepositoryPassword)]
    public async Task DevelopmentOnSqlServer_WithoutItsOwnPasswords_CreatesNoUser(
        string? seedUserPassword, string? developmentUsersPassword)
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);

        // Act: starting the app runs both seeders.
        await using var app = InDevelopment(factory, seedUserPassword, developmentUsersPassword);

        // Assert
        (await EmailsAsync(app)).Should().BeEmpty();
    }

    [Fact]
    public async Task DevelopmentOnSqlServer_WithConfiguredPasswords_CreatesAccountsThatUseThem()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);

        // Act
        await using var app = InDevelopment(factory, AdminPassword, OthersPassword);
        using var client = app.CreateClient();

        // Assert
        (await EmailsAsync(app)).Should().BeEquivalentTo(
            Admin, "creator@piece2.local", "reader@piece2.local", "test@piece7.local");
        (await LoginAsync(client, Admin, AdminPassword)).Should().Be(HttpStatusCode.OK);
        (await LoginAsync(client, "creator@piece2.local", OthersPassword)).Should().Be(HttpStatusCode.OK);
        (await LoginAsync(client, Admin, RepositoryPassword)).Should().Be(HttpStatusCode.Unauthorized);
        (await LoginAsync(client, "creator@piece2.local", RepositoryPassword))
            .Should().Be(HttpStatusCode.Unauthorized);
    }

    // The real app in Development with SQL Server selected. A null password leaves that seeder disabled.
    private static WebApplicationFactory<Program> InDevelopment(
        QuotesApiFactory factory, string? seedUserPassword, string? developmentUsersPassword) =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Database:Provider", "SqlServer");
            builder.UseSetting("Database:MigrateOnStartup", "true");
            builder.UseSetting("ConnectionStrings:Quotes", factory.ConnectionString);
            builder.UseSetting("SeedUser:Enabled", seedUserPassword is null ? "false" : "true");
            builder.UseSetting("SeedUser:Email", Admin);
            builder.UseSetting("SeedUser:Password", seedUserPassword ?? "");
            builder.UseSetting("DevelopmentUsers:Enabled", developmentUsersPassword is null ? "false" : "true");
            builder.UseSetting("DevelopmentUsers:Password", developmentUsersPassword ?? "");
        });

    private static async Task<List<string>> EmailsAsync(WebApplicationFactory<Program> app)
    {
        using var scope = app.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<QuotesDbContext>()
            .Users.AsNoTracking().Select(u => u.Email).ToListAsync();
    }

    private static async Task<HttpStatusCode> LoginAsync(HttpClient client, string email, string password) =>
        (await client.PostAsJsonAsync("/api/auth/login", new { email, password })).StatusCode;
}
