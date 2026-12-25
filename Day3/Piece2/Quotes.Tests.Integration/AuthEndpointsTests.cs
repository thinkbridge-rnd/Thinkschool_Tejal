using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Quotes.Tests.Integration.Infrastructure;

namespace Quotes.Tests.Integration;

[Collection(SqlServerCollection.Name)]
public class AuthEndpointsTests(SqlServerContainerFixture sqlServer)
{
    [Fact]
    public async Task Login_ValidCredentials_ReturnsTokensStampedByFakeClock()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();
        var now = factory.Clock.UtcNow;

        // Act
        var response = await client.PostAsJsonAsync(
            "/api/auth/login", new { email = Accounts.Creator, password = Accounts.Password });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var tokens = (await response.Content.ReadFromJsonAsync<TokenResponse>())!;
        tokens.ExpiresIn.Should().Be(900);
        tokens.RefreshToken.Should().NotBeNullOrWhiteSpace();

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(tokens.AccessToken);
        jwt.ValidFrom.Should().Be(now.UtcDateTime);
        jwt.ValidTo.Should().Be(now.AddMinutes(15).UtcDateTime);
        jwt.Claims.Should().ContainSingle(c => c.Type == "scope").Which.Value.Should().Be("quotes.write");

        var stored = await factory.WithDbAsync(db => db.RefreshTokens.SingleAsync());
        stored.ExpiresAt.Should().Be(now.AddDays(7));
        stored.Token.Should().NotBe(tokens.RefreshToken); // only the hash is stored
    }

    [Theory]
    [InlineData(Accounts.Creator, "wrong-password")]
    [InlineData("nobody@piece2.local", Accounts.Password)]
    public async Task Login_WrongPasswordOrUnknownUser_Returns401(string email, string password)
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();

        // Act
        var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await factory.WithDbAsync(db => db.RefreshTokens.CountAsync())).Should().Be(0);
    }

    [Theory]
    [InlineData("", Accounts.Password)]
    [InlineData(Accounts.Creator, "  ")]
    public async Task Login_MissingEmailOrPassword_Returns400(string email, string password)
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();

        // Act
        var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("Email and password are required.");
    }


    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Refresh_MissingOrWhitespaceToken_Returns401(string? refreshToken)
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();

        // Act
        var response = await client.PostAsJsonAsync(
            "/api/auth/refresh", new { refreshToken });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Refresh_UnknownToken_Returns401()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();

        // Act
        var response = await client.PostAsJsonAsync(
            "/api/auth/refresh", new { refreshToken = "unknown-refresh-token" });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }


    [Fact]
    public async Task Refresh_ValidToken_RotatesTokensAndNewAccessTokenIsAccepted()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();
        var login = await client.LoginAsync(Accounts.Creator);

        // Act
        var response = await client.PostAsJsonAsync(
            "/api/auth/refresh", new { refreshToken = login.RefreshToken });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var rotated = (await response.Content.ReadFromJsonAsync<TokenResponse>())!;
        rotated.RefreshToken.Should().NotBe(login.RefreshToken);
        (await client.SendAsync(HttpMethod.Post, "/api/quotes", rotated.AccessToken,
                new { author = "Author", text = "Text" }))
            .StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Theory]
    [InlineData(-1, HttpStatusCode.OK)]          // one second before the 7-day expiry
    [InlineData(0, HttpStatusCode.Unauthorized)] // exactly at expiry
    [InlineData(1, HttpStatusCode.Unauthorized)]
    public async Task Refresh_ClockMovedToAroundSevenDayExpiry_HonoursExpiryBoundary(
        int secondsFromExpiry, HttpStatusCode expected)
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();
        var login = await client.LoginAsync(Accounts.Creator);
        factory.Clock.Advance(TimeSpan.FromDays(7) + TimeSpan.FromSeconds(secondsFromExpiry));

        // Act
        var response = await client.PostAsJsonAsync(
            "/api/auth/refresh", new { refreshToken = login.RefreshToken });

        // Assert
        response.StatusCode.Should().Be(expected);
    }

    [Fact]
    public async Task Refresh_ReusedRotatedToken_Returns401AndRevokesWholeFamilyAtClockTime()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();
        var login = await client.LoginAsync(Accounts.Creator);
        var rotated = (await (await client.PostAsJsonAsync("/api/auth/refresh",
            new { refreshToken = login.RefreshToken })).Content.ReadFromJsonAsync<TokenResponse>())!;
        factory.Clock.Advance(TimeSpan.FromMinutes(30));
        var reuseTime = factory.Clock.UtcNow;

        // Act
        var replay = await client.PostAsJsonAsync(
            "/api/auth/refresh", new { refreshToken = login.RefreshToken });

        // Assert
        replay.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = rotated.RefreshToken }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var family = await factory.WithDbAsync(db => db.RefreshTokens.AsNoTracking().ToListAsync());
        family.Should().HaveCount(2).And.OnlyContain(t => t.RevokedAt == reuseTime);
    }

    // Without serializable isolation both requests could see the token as active and both succeed.
    [Fact]
    public async Task Refresh_SameTokenUsedConcurrently_AtMostOneSucceedsAndReuseRevokesTheFamily()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();

        for (var round = 0; round < 5; round++)
        {
            var login = await client.LoginAsync(Accounts.Creator);

            // Act
            var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ =>
                client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = login.RefreshToken })));

            // Assert: one winner; the others are reuse (401), never an error.
            responses.Select(r => r.StatusCode).Should().BeEquivalentTo(
            [
                HttpStatusCode.OK, HttpStatusCode.Unauthorized,
                HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized
            ]);
        }

        var active = await factory.WithDbAsync(db => db.RefreshTokens.CountAsync(t => t.RevokedAt == null));
        active.Should().Be(0);
    }

    [Fact]
    public async Task Logout_ValidRefreshToken_Returns204AndTokenCanNoLongerRefresh()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();
        var login = await client.LoginAsync(Accounts.Reader);

        // Act
        var logout = await client.PostAsJsonAsync(
            "/api/auth/logout", new { refreshToken = login.RefreshToken });

        // Assert
        logout.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = login.RefreshToken }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var stored = await factory.WithDbAsync(db => db.RefreshTokens.SingleAsync());
        stored.RevokedAt.Should().Be(factory.Clock.UtcNow);
        stored.ReplacedByToken.Should().BeNull(); // a plain logout, not a reuse
    }

    [Fact]
    public async Task Logout_MissingRefreshToken_Returns400()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();

        // Act
        var response = await client.PostAsJsonAsync("/api/auth/logout", new { refreshToken = "" });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("Refresh token is required.");
    }

    [Fact]
    public async Task ProtectedEndpoint_AccessTokenIssuedWhileClockWasAnHourBehind_Returns401AsExpired()
    {
        // Arrange: the fake clock makes the app issue a token that expired 45 minutes ago.
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();
        var realNow = factory.Clock.UtcNow;
        factory.Clock.Set(realNow.AddHours(-1));
        var expired = await client.LoginAsync(Accounts.Creator);
        factory.Clock.Set(realNow);
        var fresh = await client.LoginAsync(Accounts.Creator);

        // Act
        var withExpired = await client.SendAsync(HttpMethod.Post, "/api/quotes", expired.AccessToken,
            new { author = "Author", text = "Text" });
        var withFresh = await client.SendAsync(HttpMethod.Post, "/api/quotes", fresh.AccessToken,
            new { author = "Author", text = "Text" });

        // Assert
        withExpired.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        withExpired.Headers.WwwAuthenticate.ToString().Should().Contain("invalid_token");
        withFresh.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-jwt")]
    public async Task ProtectedEndpoint_MissingOrMalformedToken_Returns401(string? accessToken)
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();

        // Act
        var response = await client.SendAsync(HttpMethod.Post, "/api/quotes", accessToken,
            new { author = "Author", text = "Text" });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await factory.WithDbAsync(db => db.Quotes.CountAsync())).Should().Be(0);
    }
}
