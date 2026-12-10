using System.IdentityModel.Tokens.Jwt;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using NSubstitute;
using Piece2.Configuration;
using Piece2.Models;
using Piece2.Services;

namespace Quotes.Tests.Unit.Services;

// Test signing keys are all-zero placeholders: 32 bytes = 43 'A' + '=', 16 bytes = 22 'A' + '=='.
public class JwtTokenServiceTests
{
    // Binds the "Jwt" section the same way AddInfrastructure does.
    private static IOptions<JwtOptions> BindJwtOptions(IConfiguration configuration) =>
        Options.Create(
            configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions());

    [Fact]
    public void CreateAccessToken_NoConfiguredExpiry_ExpiresFifteenMinutesAfterClockNow()
    {
        // Arrange
        var now = new DateTimeOffset(2026, 3, 1, 9, 30, 0, TimeSpan.Zero);
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(now);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:SecretKey"] = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=",
            ["Jwt:Issuer"] = "Piece2",
            ["Jwt:Audience"] = "QuotesApi"
        }).Build();
        var service = new JwtTokenService(BindJwtOptions(configuration), clock);
        var user = new User("reader@piece2.test", "hash");

        // Act
        var token = service.CreateAccessToken(user);

        // Assert
        token.ExpiresAt.Should().Be(now.AddMinutes(15));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(60)]
    public void CreateAccessToken_ConfiguredExpiry_ExpiresConfiguredMinutesAfterClockNow(int minutes)
    {
        // Arrange
        var now = new DateTimeOffset(2026, 3, 1, 9, 30, 0, TimeSpan.Zero);
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(now);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:SecretKey"] = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=",
            ["Jwt:Issuer"] = "Piece2",
            ["Jwt:Audience"] = "QuotesApi",
            ["Jwt:AccessTokenExpiryMinutes"] = minutes.ToString()
        }).Build();
        var service = new JwtTokenService(BindJwtOptions(configuration), clock);
        var user = new User("reader@piece2.test", "hash");

        // Act
        var token = service.CreateAccessToken(user);

        // Assert
        token.ExpiresAt.Should().Be(now.AddMinutes(minutes));
    }

    [Fact]
    public void CreateAccessToken_FixedClock_StampsIssuedAtNotBeforeAndExpiryFromClock()
    {
        // Arrange
        var now = new DateTimeOffset(2026, 3, 1, 9, 30, 0, TimeSpan.Zero);
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(now);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:SecretKey"] = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=",
            ["Jwt:Issuer"] = "Piece2",
            ["Jwt:Audience"] = "QuotesApi"
        }).Build();
        var service = new JwtTokenService(BindJwtOptions(configuration), clock);
        var user = new User("reader@piece2.test", "hash");

        // Act
        var token = service.CreateAccessToken(user);

        // Assert
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token.Token);
        jwt.ValidFrom.Should().Be(now.UtcDateTime);
        jwt.ValidTo.Should().Be(now.AddMinutes(15).UtcDateTime);
        jwt.Claims.Should().ContainSingle(c => c.Type == JwtRegisteredClaimNames.Iat)
            .Which.Value.Should().Be(now.ToUnixTimeSeconds().ToString());
    }

    [Fact]
    public void CreateAccessToken_ClockAdvancesBetweenCalls_EachTokenUsesCurrentClockTime()
    {
        // Arrange
        var first = new DateTimeOffset(2026, 3, 1, 9, 30, 0, TimeSpan.Zero);
        var second = first.AddHours(2);
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(first, second);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:SecretKey"] = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=",
            ["Jwt:Issuer"] = "Piece2",
            ["Jwt:Audience"] = "QuotesApi"
        }).Build();
        var service = new JwtTokenService(BindJwtOptions(configuration), clock);
        var user = new User("reader@piece2.test", "hash");

        // Act
        var firstToken = service.CreateAccessToken(user);
        var secondToken = service.CreateAccessToken(user);

        // Assert
        firstToken.ExpiresAt.Should().Be(first.AddMinutes(15));
        secondToken.ExpiresAt.Should().Be(second.AddMinutes(15));
    }

    [Fact]
    public void CreateAccessToken_AnyUser_UsesConfiguredIssuerAudienceAndUserIdentity()
    {
        // Arrange
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(new DateTimeOffset(2026, 3, 1, 9, 30, 0, TimeSpan.Zero));
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:SecretKey"] = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=",
            ["Jwt:Issuer"] = "Piece2",
            ["Jwt:Audience"] = "QuotesApi"
        }).Build();
        var service = new JwtTokenService(BindJwtOptions(configuration), clock);
        var user = new User("creator@piece2.test", "hash");

        // Act
        var token = service.CreateAccessToken(user);

        // Assert
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token.Token);
        jwt.Issuer.Should().Be("Piece2");
        jwt.Audiences.Should().Equal("QuotesApi");
        jwt.Subject.Should().Be(user.Id.ToString());
        jwt.Claims.Should().ContainSingle(c => c.Type == JwtRegisteredClaimNames.Email)
            .Which.Value.Should().Be("creator@piece2.test");
    }

    [Fact]
    public void CreateAccessToken_UserWithPermissions_AddsOneOrdinalSortedScopeClaim()
    {
        // Arrange
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(new DateTimeOffset(2026, 3, 1, 9, 30, 0, TimeSpan.Zero));
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:SecretKey"] = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=",
            ["Jwt:Issuer"] = "Piece2",
            ["Jwt:Audience"] = "QuotesApi"
        }).Build();
        var service = new JwtTokenService(BindJwtOptions(configuration), clock);
        var user = new User("admin@piece2.test", "hash");
        user.GrantPermission(Permissions.QuotesWrite);
        user.GrantPermission(Permissions.QuotesAdmin);

        // Act
        var token = service.CreateAccessToken(user);

        // Assert
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token.Token);
        jwt.Claims.Should().ContainSingle(c => c.Type == "scope")
            .Which.Value.Should().Be("quotes.admin quotes.write");
    }

    [Fact]
    public void CreateAccessToken_UserWithoutPermissions_OmitsScopeClaim()
    {
        // Arrange
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(new DateTimeOffset(2026, 3, 1, 9, 30, 0, TimeSpan.Zero));
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:SecretKey"] = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=",
            ["Jwt:Issuer"] = "Piece2",
            ["Jwt:Audience"] = "QuotesApi"
        }).Build();
        var service = new JwtTokenService(BindJwtOptions(configuration), clock);
        var user = new User("reader@piece2.test", "hash");

        // Act
        var token = service.CreateAccessToken(user);

        // Assert
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(token.Token);
        jwt.Claims.Should().NotContain(c => c.Type == "scope");
    }

    [Theory]
    [InlineData(null, "Piece2", "QuotesApi", "JWT secret key is missing.")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAA==", "Piece2", "QuotesApi",
        "JWT secret key must be exactly 32 bytes (256 bits).")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=", null, "QuotesApi", "JWT issuer is missing.")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=", "Piece2", null, "JWT audience is missing.")]
    public void Constructor_MissingOrInvalidSetting_ThrowsWithReason(
        string? secretKey, string? issuer, string? audience, string expectedMessage)
    {
        // Arrange
        var clock = Substitute.For<IClock>();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:SecretKey"] = secretKey,
            ["Jwt:Issuer"] = issuer,
            ["Jwt:Audience"] = audience
        }).Build();

        // Act
        var act = () => new JwtTokenService(BindJwtOptions(configuration), clock);

        // Assert
        act.Should().Throw<InvalidOperationException>().WithMessage(expectedMessage);
    }

    [Fact]
    public void Constructor_SecretKeyNotBase64_ThrowsFormatException()
    {
        // Arrange
        var clock = Substitute.For<IClock>();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:SecretKey"] = "not base64 !",
            ["Jwt:Issuer"] = "Piece2",
            ["Jwt:Audience"] = "QuotesApi"
        }).Build();

        // Act
        var act = () => new JwtTokenService(BindJwtOptions(configuration), clock);

        // Assert
        act.Should().Throw<FormatException>();
    }
}
