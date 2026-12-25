using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Piece2.Data;

namespace Tests.Integration;

// Boots the real app in Production and Development with different SeedUser / DevelopmentUsers
// settings, and checks which accounts exist and which passwords work.
public sealed class ConfiguredDevelopmentUsersTests : IDisposable
{
    private const string RepositoryPassword = "Test@12345";
    private const string AdminPassword = "Admin-Only-Pass-1!";
    private const string UsersPassword = "Other-Users-Pass-2!";
    private const string Admin = "admin@piece2.local";

    private static readonly string[] NonAdmins =
        ["creator@piece2.local", "reader@piece2.local", "test@piece7.local"];

    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"piece2-devusers-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
    }

    [Theory]
    [InlineData(null, UsersPassword)]
    [InlineData("false", UsersPassword)]
    [InlineData("yes", UsersPassword)]            // not a boolean
    [InlineData("true", null)]
    [InlineData("true", "   ")]
    [InlineData("true", RepositoryPassword)]
    [InlineData("true", " " + RepositoryPassword)]
    public async Task Production_WithoutValidExplicitConfiguration_CreatesNobody(string? enabled, string? password)
    {
        await using var app = Start("Production", devUsersEnabled: enabled, devUsersPassword: password);

        (await Emails(app)).Should().BeEmpty();
    }

    [Fact]
    public async Task Production_BothConfigured_CreatesFourAccountsWithSeparatePasswords()
    {
        await using var app = Start("Production", AdminPassword, "true", UsersPassword);
        using var client = app.CreateClient();

        (await Emails(app)).Should().BeEquivalentTo([Admin, .. NonAdmins]);
        (await Permissions(app)).Should().BeEquivalentTo(
            "admin@piece2.local:quotes.admin", "admin@piece2.local:quotes.write", "creator@piece2.local:quotes.write");

        (await Login(client, Admin, AdminPassword)).Should().Be(HttpStatusCode.OK);
        (await Login(client, Admin, UsersPassword)).Should().Be(HttpStatusCode.Unauthorized);

        foreach (var email in NonAdmins)
        {
            (await Login(client, email, UsersPassword)).Should().Be(HttpStatusCode.OK);
            (await Login(client, email, AdminPassword)).Should().Be(HttpStatusCode.Unauthorized);
        }

        foreach (var email in NonAdmins.Append(Admin))
            (await Login(client, email, RepositoryPassword)).Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Production_RepositoryPasswordForAdmin_CreatesNobody()
    {
        await using var app = Start("Production", adminPassword: RepositoryPassword);

        (await Emails(app)).Should().BeEmpty();
    }

    [Fact]
    public async Task Production_Restart_KeepsHashesAndDoesNotDuplicatePermissions()
    {
        Dictionary<string, string> before;
        string[] permissionsBefore;

        await using (var first = Start("Production", AdminPassword, "true", UsersPassword))
        {
            before = await Hashes(first);
            permissionsBefore = await Permissions(first);
        }

        // Even a changed secret must not replace stored passwords.
        await using var second = Start("Production", "Changed-Pass-3!", "true", "Changed-Pass-4!");

        (await Hashes(second)).Should().BeEquivalentTo(before);
        (await Permissions(second)).Should().BeEquivalentTo(permissionsBefore);
    }

    [Fact]
    public async Task Development_WithoutConfiguration_CreatesAllFourWithTheRepositoryPassword()
    {
        await using var app = Start("Development");
        using var client = app.CreateClient();

        foreach (var email in NonAdmins.Append(Admin))
            (await Login(client, email, RepositoryPassword)).Should().Be(HttpStatusCode.OK);

        (await Emails(app)).Should().HaveCount(4);
    }

    private WebApplicationFactory<Program> Start(
        string environment,
        string? adminPassword = null,
        string? devUsersEnabled = null,
        string? devUsersPassword = null)
    {
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment(environment);
            b.UseSetting("Jwt:SecretKey", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
            b.UseSetting("ConnectionStrings:Quotes", $"Data Source={_dbPath}");
            // Explicit values, so user secrets on a developer machine cannot change the result.
            b.UseSetting("SeedUser:Enabled", adminPassword is null ? "false" : "true");
            b.UseSetting("SeedUser:Email", Admin);
            b.UseSetting("SeedUser:Password", adminPassword ?? "");
            b.UseSetting("DevelopmentUsers:Enabled", devUsersEnabled ?? "");
            b.UseSetting("DevelopmentUsers:Password", devUsersPassword ?? "");
        });

        _ = factory.Services; // starts the app: migrations, then seeding
        return factory;
    }

    private static async Task<HttpStatusCode> Login(HttpClient client, string email, string password) =>
        (await client.PostAsJsonAsync("/api/auth/login", new { email, password })).StatusCode;

    private static async Task<T> WithDb<T>(WebApplicationFactory<Program> app, Func<QuotesDbContext, Task<T>> read)
    {
        using var scope = app.Services.CreateScope();
        return await read(scope.ServiceProvider.GetRequiredService<QuotesDbContext>());
    }

    private static Task<string[]> Emails(WebApplicationFactory<Program> app) =>
        WithDb(app, db => db.Users.Select(u => u.Email).ToArrayAsync());

    private static Task<Dictionary<string, string>> Hashes(WebApplicationFactory<Program> app) =>
        WithDb(app, db => db.Users.ToDictionaryAsync(u => u.Email, u => u.PasswordHash));

    private static Task<string[]> Permissions(WebApplicationFactory<Program> app) =>
        WithDb(app, async db => (await db.Users.AsNoTracking().ToListAsync())
            .SelectMany(u => u.Permissions.Select(p => $"{u.Email}:{p.Name}")).ToArray());
}
