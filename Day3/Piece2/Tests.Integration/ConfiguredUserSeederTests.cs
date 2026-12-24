using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Piece2.Data;
using Piece2.Models;

namespace Tests.Integration;

// Seeder behaviour against a real, migrated SQLite database.
public sealed class ConfiguredUserSeederTests : IAsyncLifetime
{
    private const string Email = "seed.admin@piece2.local";
    private const string Password = "Seed-Pass-123!";

    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"piece2-seeduser-{Guid.NewGuid():N}.db");

    public async Task InitializeAsync()
    {
        await using var db = CreateDb();
        await db.Database.MigrateAsync();
    }

    public Task DisposeAsync()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task ValidConfiguration_CreatesUserWithNormalizedEmailAndAllPermissions()
    {
        var result = await Seed(Config("true", "  Seed.Admin@Piece2.LOCAL ", Password));

        result.Should().Be(SeedUserResult.Created);

        var user = await SingleUser();
        user.Email.Should().Be(Email);
        user.Permissions.Select(p => p.Name).Should().BeEquivalentTo(Permissions.All);
    }

    [Fact]
    public async Task CreatedUser_PasswordIsBCryptHashAndVerifies()
    {
        await Seed(Config("true", Email, Password));

        var user = await SingleUser();
        user.PasswordHash.Should().NotBe(Password).And.StartWith("$2");
        BCrypt.Net.BCrypt.Verify(Password, user.PasswordHash).Should().BeTrue();
        BCrypt.Net.BCrypt.Verify("wrong-password", user.PasswordHash).Should().BeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("false")]
    [InlineData("")]
    [InlineData("not-a-bool")]
    public async Task Disabled_DoesNotCreateUser(string? enabled)
    {
        var result = await Seed(Config(enabled, Email, Password));

        result.Should().Be(SeedUserResult.Disabled);
        (await UserCount()).Should().Be(0);
    }

    [Theory]
    [InlineData(null, Password)]
    [InlineData("   ", Password)]
    [InlineData(Email, null)]
    [InlineData(Email, "")]
    public async Task MissingConfiguration_DoesNotCreateUser(string? email, string? password)
    {
        var result = await Seed(Config("true", email, password));

        result.Should().Be(SeedUserResult.MissingConfiguration);
        (await UserCount()).Should().Be(0);
    }

    [Fact]
    public async Task ExistingUser_PasswordIsNotOverwritten()
    {
        await Seed(Config("true", Email, Password));
        var originalHash = (await SingleUser()).PasswordHash;

        var result = await Seed(Config("true", Email, "A-Different-Password-1!"));

        result.Should().Be(SeedUserResult.Unchanged);
        var user = await SingleUser();
        user.PasswordHash.Should().Be(originalHash);
        BCrypt.Net.BCrypt.Verify(Password, user.PasswordHash).Should().BeTrue();
    }

    [Fact]
    public async Task ExistingUser_DifferentEmailCase_IsFoundNotDuplicated()
    {
        await Seed(Config("true", Email, Password));

        var result = await Seed(Config("true", Email.ToUpperInvariant(), Password));

        result.Should().Be(SeedUserResult.Unchanged);
        (await UserCount()).Should().Be(1);
    }

    [Fact]
    public async Task ExistingUserMissingPermissions_GrantsOnlyMissingOnes()
    {
        await using (var db = CreateDb())
        {
            var user = new User(Email, BCrypt.Net.BCrypt.HashPassword(Password));
            user.GrantPermission(Permissions.QuotesWrite);
            db.Users.Add(user);
            await db.SaveChangesAsync();
        }

        var result = await Seed(Config("true", Email, Password));

        result.Should().Be(SeedUserResult.PermissionsUpdated);
        (await SingleUser()).Permissions.Select(p => p.Name)
            .Should().BeEquivalentTo(Permissions.All);
    }

    [Fact]
    public async Task ExistingUserWithAllPermissions_WritesNothing()
    {
        await Seed(Config("true", Email, Password));

        await using var db = CreateDb();
        var result = await ConfiguredUserSeeder.SeedAsync(
            db, Config("true", Email, Password), NullLogger.Instance);

        result.Should().Be(SeedUserResult.Unchanged);
        db.ChangeTracker.HasChanges().Should().BeFalse();
    }

    private QuotesDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<QuotesDbContext>()
            .UseSqlite($"Data Source={_dbPath}")
            .Options);

    private async Task<SeedUserResult> Seed(IConfiguration config)
    {
        await using var db = CreateDb();
        return await ConfiguredUserSeeder.SeedAsync(db, config, NullLogger.Instance);
    }

    private async Task<User> SingleUser()
    {
        await using var db = CreateDb();
        return await db.Users.SingleAsync();
    }

    private async Task<int> UserCount()
    {
        await using var db = CreateDb();
        return await db.Users.CountAsync();
    }

    internal static IConfiguration Config(string? enabled, string? email, string? password) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SeedUser:Enabled"] = enabled,
                ["SeedUser:Email"] = email,
                ["SeedUser:Password"] = password
            })
            .Build();
}

// Boots the real app in the Production environment, as Azure Container Apps does.
public sealed class ConfiguredUserSeederProductionTests
{
    private const string Email = "seed.admin@piece2.local";
    private const string Password = "Seed-Pass-123!";

    [Fact]
    public async Task Production_SeedEnabled_SeedUserCanLogInWithAdminScope()
    {
        await using var app = new ProductionApp(enabled: "true");

        var response = await app.Client.PostAsJsonAsync(
            "/api/auth/login", new { email = Email, password = Password });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var tokens = await response.Content.ReadFromJsonAsync<LoginResponse>();
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(tokens!.AccessToken);
        jwt.Claims.Single(c => c.Type == "scope").Value
            .Should().Be("quotes.admin quotes.write");
    }

    [Fact]
    public async Task Production_SeedEnabled_DoesNotCreateDevelopmentUsers()
    {
        await using var app = new ProductionApp(enabled: "true");

        var response = await app.Client.PostAsJsonAsync(
            "/api/auth/login", new { email = "admin@piece2.local", password = "Test@12345" });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Production_SeedEnabled_WrongPasswordIsRejected()
    {
        await using var app = new ProductionApp(enabled: "true");

        var response = await app.Client.PostAsJsonAsync(
            "/api/auth/login", new { email = Email, password = "wrong-password" });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Production_SeedDisabled_NoUserIsCreated()
    {
        await using var app = new ProductionApp(enabled: "false");

        var response = await app.Client.PostAsJsonAsync(
            "/api/auth/login", new { email = Email, password = Password });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private sealed class ProductionApp : IAsyncDisposable
    {
        private readonly string _dbPath =
            Path.Combine(Path.GetTempPath(), $"piece2-seeduser-prod-{Guid.NewGuid():N}.db");

        private readonly WebApplicationFactory<Program> _factory;

        public HttpClient Client { get; }

        public ProductionApp(string enabled)
        {
            var secretKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

            _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            {
                b.UseEnvironment("Production");
                b.UseSetting("Jwt:SecretKey", secretKey);
                b.UseSetting("ConnectionStrings:Quotes", $"Data Source={_dbPath}");
                b.UseSetting("SeedUser:Enabled", enabled);
                b.UseSetting("SeedUser:Email", Email);
                b.UseSetting("SeedUser:Password", Password);
            });

            Client = _factory.CreateClient(); // starts the app -> migrations -> seeding
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _factory.DisposeAsync();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(_dbPath);
        }
    }

    private sealed record LoginResponse(
        [property: JsonPropertyName("access_token")] string AccessToken);
}
