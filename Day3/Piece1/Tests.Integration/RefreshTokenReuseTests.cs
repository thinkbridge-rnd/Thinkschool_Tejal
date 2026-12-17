using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Piece1.Data;
using Piece1.Models;

namespace Tests.Integration;

public sealed class RefreshTokenReuseTests : IAsyncLifetime
{
    private const string Email = "reuse@piece7.test";
    private const string Password = "Test@12345";

    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"piece7-reuse-{Guid.NewGuid():N}.db");

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        var secretKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Testing"); // skip the Development seed user
            b.UseSetting("Jwt:SecretKey", secretKey);
            b.UseSetting("ConnectionStrings:Quotes", $"Data Source={_dbPath}");
        });

        _client = _factory.CreateClient(); // starts the app -> runs migrations

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        db.Users.Add(new User(Email, BCrypt.Net.BCrypt.HashPassword(Password)));
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
    }

    [Fact]
    public async Task Reusing_a_rotated_refresh_token_revokes_the_whole_family()
    {
        // Login -> R1
        var login = await _client.PostAsJsonAsync(
            "/api/auth/login", new { email = Email, password = Password });
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        var r1 = (await login.Content.ReadFromJsonAsync<TokenResponse>())!.RefreshToken;

        // Legit rotation: R1 -> R2
        var rotate = await Refresh(r1);
        rotate.StatusCode.Should().Be(HttpStatusCode.OK);
        var r2 = (await rotate.Content.ReadFromJsonAsync<TokenResponse>())!.RefreshToken;
        r2.Should().NotBe(r1);

        // Attacker replays the already-rotated R1 -> reuse detected
        (await Refresh(r1)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // The legitimate holder's R2 is now dead too: the chain is killed
        (await Refresh(r2)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // DB: every token in the family is revoked
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        var family = await db.RefreshTokens.AsNoTracking().ToListAsync();

        family.Should().HaveCount(2);
        family.Select(t => t.FamilyId).Distinct().Should().ContainSingle();
        family.Should().OnlyContain(t => t.RevokedAt != null);
    }

    private Task<HttpResponseMessage> Refresh(string refreshToken) =>
        _client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken });

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string AccessToken,
        [property: JsonPropertyName("refresh_token")] string RefreshToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);
}
