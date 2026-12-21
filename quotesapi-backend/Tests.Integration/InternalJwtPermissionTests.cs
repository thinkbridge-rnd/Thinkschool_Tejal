using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Piece2.Data;
using Piece2.Models;

namespace Tests.Integration;

public sealed class InternalJwtPermissionTests : IAsyncLifetime
{
    private const string Password = "Test@12345";
    private const string Reader = "reader@piece2.local";
    private const string Creator = "creator@piece2.local";
    private const string Admin = "admin@piece2.local";

    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"piece2-permissions-{Guid.NewGuid():N}.db");

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        var secretKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Testing"); // Program.cs does not seed here; we seed explicitly
            b.UseSetting("Jwt:SecretKey", secretKey);
            b.UseSetting("ConnectionStrings:Quotes", $"Data Source={_dbPath}");
        });

        _client = _factory.CreateClient(); // starts the app -> runs migrations

        await WithDb(db => DevelopmentUserSeeder.SeedAsync(db));
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
    }

    [Theory]
    [InlineData(Reader, null)]
    [InlineData(Creator, "quotes.write")]
    [InlineData(Admin, "quotes.admin quotes.write")]
    public async Task Login_IssuesScopeClaimMatchingDatabasePermissions(
        string email, string? expectedScope)
    {
        var tokens = await Login(email);

        Scope(tokens.AccessToken).Should().Be(expectedScope);
    }

    [Fact]
    public async Task Login_KeepsExistingIssuerAudienceAndExpiry()
    {
        var tokens = await Login(Admin);
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(tokens.AccessToken);

        jwt.Issuer.Should().Be("Piece2");
        jwt.Audiences.Should().ContainSingle().Which.Should().Be("QuotesApi");
        (jwt.ValidTo - jwt.ValidFrom).Should().Be(TimeSpan.FromMinutes(15));
        tokens.ExpiresIn.Should().Be(900);
        jwt.Claims.Where(c => c.Type == "scope").Should().ContainSingle();
    }

    [Fact]
    public async Task Refresh_IssuesAccessTokenWithCurrentDatabasePermissions()
    {
        var login = await Login(Creator);
        Scope(login.AccessToken).Should().Be("quotes.write");

        // Grant a permission after login: the next refreshed token must include it.
        await ChangePermissions(Creator, u => u.GrantPermission(Permissions.QuotesAdmin));
        var afterGrant = await Refresh(login.RefreshToken);
        Scope(afterGrant.AccessToken).Should().Be("quotes.admin quotes.write");

        // Revoke everything: the next refreshed token must have no scope claim.
        await ChangePermissions(Creator, u =>
        {
            u.RevokePermission(Permissions.QuotesWrite);
            u.RevokePermission(Permissions.QuotesAdmin);
        });
        var afterRevoke = await Refresh(afterGrant.RefreshToken);
        Scope(afterRevoke.AccessToken).Should().BeNull();
    }

    [Fact]
    public async Task Seed_RunTwice_CorrectsPermissionsWithoutDuplicates()
    {
        // Give the reader a permission it should not have, and remove one from the admin.
        await ChangePermissions(Reader, u => u.GrantPermission(Permissions.QuotesAdmin));
        await ChangePermissions(Admin, u => u.RevokePermission(Permissions.QuotesAdmin));

        await WithDb(db => DevelopmentUserSeeder.SeedAsync(db));
        await WithDb(db => DevelopmentUserSeeder.SeedAsync(db));

        await WithDb(async db =>
        {
            var users = await db.Users.AsNoTracking().ToListAsync();

            users.Select(u => u.Email).Should().OnlyHaveUniqueItems();

            Names(users, Reader).Should().BeEmpty();
            Names(users, Creator).Should().BeEquivalentTo(["quotes.write"]);
            Names(users, Admin).Should().BeEquivalentTo(["quotes.write", "quotes.admin"]);
        });
    }

    private static IEnumerable<string> Names(List<User> users, string email) =>
        users.Single(u => u.Email == email).Permissions.Select(p => p.Name);

    private static string? Scope(string accessToken) =>
        new JwtSecurityTokenHandler().ReadJwtToken(accessToken)
            .Claims.SingleOrDefault(c => c.Type == "scope")?.Value;

    private async Task<TokenResponse> Login(string email)
    {
        var response = await _client.PostAsJsonAsync(
            "/api/auth/login", new { email, password = Password });
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<TokenResponse>())!;
    }

    private async Task<TokenResponse> Refresh(string refreshToken)
    {
        var response = await _client.PostAsJsonAsync(
            "/api/auth/refresh", new { refreshToken });
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<TokenResponse>())!;
    }

    private Task ChangePermissions(string email, Action<User> change) =>
        WithDb(async db =>
        {
            var user = await db.Users.SingleAsync(u => u.Email == email);
            change(user);
            await db.SaveChangesAsync();
        });

    private async Task WithDb(Func<QuotesDbContext, Task> action)
    {
        using var scope = _factory.Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<QuotesDbContext>());
    }

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string AccessToken,
        [property: JsonPropertyName("refresh_token")] string RefreshToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);
}
