using FluentAssertions;
using NSubstitute;
using Piece2.Models;
using Piece2.Services;

namespace Quotes.Tests.Unit.Services;

public class RefreshTokenRotationTests
{
    [Fact]
    public void Evaluate_UnrevokedTokenBeforeExpiry_ReturnsActive()
    {
        // Arrange
        var now = new DateTimeOffset(2026, 1, 10, 12, 0, 0, TimeSpan.Zero);
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(now);
        var token = new RefreshToken("hash-1", Guid.NewGuid(), now.AddDays(3), Guid.NewGuid());
        var rotation = new RefreshTokenRotation(clock);

        // Act
        var state = rotation.Evaluate(token);

        // Assert
        state.Should().Be(RefreshTokenState.Active);
    }

    [Fact]
    public void Evaluate_TokenExpiringExactlyNow_ReturnsExpired()
    {
        // Arrange
        var now = new DateTimeOffset(2026, 1, 10, 12, 0, 0, TimeSpan.Zero);
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(now);
        var token = new RefreshToken("hash-1", Guid.NewGuid(), expiresAt: now, Guid.NewGuid());
        var rotation = new RefreshTokenRotation(clock);

        // Act
        var state = rotation.Evaluate(token);

        // Assert
        state.Should().Be(RefreshTokenState.Expired);
    }

    [Fact]
    public void Evaluate_TokenExpiringOneTickAfterNow_ReturnsActive()
    {
        // Arrange
        var now = new DateTimeOffset(2026, 1, 10, 12, 0, 0, TimeSpan.Zero);
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(now);
        var token = new RefreshToken("hash-1", Guid.NewGuid(), now.AddTicks(1), Guid.NewGuid());
        var rotation = new RefreshTokenRotation(clock);

        // Act
        var state = rotation.Evaluate(token);

        // Assert
        state.Should().Be(RefreshTokenState.Active);
    }

    [Fact]
    public void Evaluate_ClockAdvancesPastExpiry_ChangesFromActiveToExpired()
    {
        // Arrange
        var issuedAt = new DateTimeOffset(2026, 1, 10, 12, 0, 0, TimeSpan.Zero);
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(issuedAt.AddDays(6), issuedAt.AddDays(8));
        var token = new RefreshToken("hash-1", Guid.NewGuid(), issuedAt.AddDays(7), Guid.NewGuid());
        var rotation = new RefreshTokenRotation(clock);

        // Act
        var before = rotation.Evaluate(token);
        var after = rotation.Evaluate(token);

        // Assert
        before.Should().Be(RefreshTokenState.Active);
        after.Should().Be(RefreshTokenState.Expired);
    }

    [Fact]
    public void Evaluate_RevokedWithoutReplacement_ReturnsRevokedNotReuse()
    {
        // Arrange: a logged-out token (revoked, never rotated)
        var now = new DateTimeOffset(2026, 1, 10, 12, 0, 0, TimeSpan.Zero);
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(now);
        var token = new RefreshToken("hash-1", Guid.NewGuid(), now.AddDays(3), Guid.NewGuid());
        token.Revoke(now.AddMinutes(-5));
        var rotation = new RefreshTokenRotation(clock);

        // Act
        var state = rotation.Evaluate(token);

        // Assert
        state.Should().Be(RefreshTokenState.Revoked);
    }

    [Fact]
    public void Evaluate_RotatedToken_ReturnsReuseDetected()
    {
        // Arrange
        var now = new DateTimeOffset(2026, 1, 10, 12, 0, 0, TimeSpan.Zero);
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(now);
        var token = new RefreshToken("hash-1", Guid.NewGuid(), now.AddDays(3), Guid.NewGuid());
        token.Revoke(now.AddMinutes(-5), replacedByToken: "hash-2");
        var rotation = new RefreshTokenRotation(clock);

        // Act
        var state = rotation.Evaluate(token);

        // Assert
        state.Should().Be(RefreshTokenState.ReuseDetected);
    }

    [Fact]
    public void Evaluate_RotatedTokenThatHasAlsoExpired_StillReturnsReuseDetected()
    {
        // Arrange: an attacker replaying an old, expired, already-rotated token
        var now = new DateTimeOffset(2026, 1, 10, 12, 0, 0, TimeSpan.Zero);
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(now);
        var token = new RefreshToken("hash-1", Guid.NewGuid(), now.AddDays(-1), Guid.NewGuid());
        token.Revoke(now.AddDays(-3), replacedByToken: "hash-2");
        var rotation = new RefreshTokenRotation(clock);

        // Act
        var state = rotation.Evaluate(token);

        // Assert
        state.Should().Be(RefreshTokenState.ReuseDetected);
    }

    [Fact]
    public void Rotate_ActiveToken_RevokesItAtClockTimeAndLinksReplacement()
    {
        // Arrange
        var now = new DateTimeOffset(2026, 1, 10, 12, 0, 0, TimeSpan.Zero);
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(now);
        var current = new RefreshToken("hash-1", Guid.NewGuid(), now.AddDays(3), Guid.NewGuid());
        var rotation = new RefreshTokenRotation(clock);

        // Act
        rotation.Rotate(current, "hash-2");

        // Assert
        current.RevokedAt.Should().Be(now);
        current.ReplacedByToken.Should().Be("hash-2");
    }

    [Fact]
    public void Rotate_ActiveToken_IssuesReplacementInSameFamilyExpiringSevenDaysFromNow()
    {
        // Arrange
        var now = new DateTimeOffset(2026, 1, 10, 12, 0, 0, TimeSpan.Zero);
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(now);
        var userId = Guid.NewGuid();
        var familyId = Guid.NewGuid();
        var current = new RefreshToken("hash-1", userId, now.AddDays(3), familyId);
        var rotation = new RefreshTokenRotation(clock);

        // Act
        var replacement = rotation.Rotate(current, "hash-2");

        // Assert
        replacement.Token.Should().Be("hash-2");
        replacement.UserId.Should().Be(userId);
        replacement.FamilyId.Should().Be(familyId);
        replacement.ExpiresAt.Should().Be(now.AddDays(7));
        replacement.RevokedAt.Should().BeNull();
        replacement.ReplacedByToken.Should().BeNull();
    }

    [Fact]
    public void Rotate_Replacement_StaysActiveUntilExactlySevenDaysLater()
    {
        // Arrange
        var rotatedAt = new DateTimeOffset(2026, 1, 10, 12, 0, 0, TimeSpan.Zero);
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(
            rotatedAt,                                // Rotate
            rotatedAt.AddDays(7).AddTicks(-1),        // first Evaluate
            rotatedAt.AddDays(7));                    // second Evaluate
        var current = new RefreshToken("hash-1", Guid.NewGuid(), rotatedAt.AddDays(1), Guid.NewGuid());
        var rotation = new RefreshTokenRotation(clock);

        // Act
        var replacement = rotation.Rotate(current, "hash-2");
        var justBeforeExpiry = rotation.Evaluate(replacement);
        var atExpiry = rotation.Evaluate(replacement);

        // Assert
        justBeforeExpiry.Should().Be(RefreshTokenState.Active);
        atExpiry.Should().Be(RefreshTokenState.Expired);
    }

    [Fact]
    public void RevokeFamily_AfterReuseOfRotatedToken_RevokesEveryTokenIncludingTheLiveOne()
    {
        // Arrange: R1 -> R2 -> R3 rotated legitimately; then R1 is replayed.
        var loginAt = new DateTimeOffset(2026, 1, 10, 12, 0, 0, TimeSpan.Zero);
        var reuseAt = loginAt.AddHours(3);
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(loginAt.AddHours(1), loginAt.AddHours(2), reuseAt);
        var familyId = Guid.NewGuid();
        var r1 = new RefreshToken("hash-1", Guid.NewGuid(), loginAt.AddDays(7), familyId);
        var rotation = new RefreshTokenRotation(clock);
        var r2 = rotation.Rotate(r1, "hash-2");
        var r3 = rotation.Rotate(r2, "hash-3");
        var replayed = rotation.Evaluate(r1); // reuse is decided from revocation state only

        // Act
        rotation.RevokeFamily([r1, r2, r3]);

        // Assert
        replayed.Should().Be(RefreshTokenState.ReuseDetected);
        new[] { r1, r2, r3 }.Should().OnlyContain(t => t.RevokedAt == reuseAt);
        rotation.Evaluate(r3).Should().NotBe(RefreshTokenState.Active);
    }

    [Fact]
    public void RevokeFamily_TokensWithReplacements_KeepsReplacementChain()
    {
        // Arrange
        var now = new DateTimeOffset(2026, 1, 10, 12, 0, 0, TimeSpan.Zero);
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(now);
        var familyId = Guid.NewGuid();
        var rotated = new RefreshToken("hash-1", Guid.NewGuid(), now.AddDays(6), familyId);
        rotated.Revoke(now.AddHours(-1), replacedByToken: "hash-2");
        var live = new RefreshToken("hash-2", rotated.UserId, now.AddDays(7), familyId);
        var rotation = new RefreshTokenRotation(clock);

        // Act
        rotation.RevokeFamily([rotated, live]);

        // Assert
        rotated.ReplacedByToken.Should().Be("hash-2");
        live.ReplacedByToken.Should().BeNull();
        rotation.Evaluate(rotated).Should().Be(RefreshTokenState.ReuseDetected);
        rotation.Evaluate(live).Should().Be(RefreshTokenState.Revoked);
    }

    [Fact]
    public void RevokeFamily_TokenAlreadyRevoked_OverwritesRevokedAtWithCurrentClockTime()
    {
        // Arrange
        var originalRevocation = new DateTimeOffset(2026, 1, 10, 12, 0, 0, TimeSpan.Zero);
        var reuseAt = originalRevocation.AddHours(5);
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(reuseAt);
        var token = new RefreshToken("hash-1", Guid.NewGuid(), reuseAt.AddDays(1), Guid.NewGuid());
        token.Revoke(originalRevocation, replacedByToken: "hash-2");
        var rotation = new RefreshTokenRotation(clock);

        // Act
        rotation.RevokeFamily([token]);

        // Assert
        token.RevokedAt.Should().Be(reuseAt);
    }
}
