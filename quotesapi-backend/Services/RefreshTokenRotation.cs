using Piece2.Models;

namespace Piece2.Services;

public enum RefreshTokenState
{
    // Not revoked and not yet expired: may be rotated.
    Active,

    // Past its expiry time.
    Expired,

    // Revoked without a replacement (e.g. logout or family revocation).
    Revoked,

    // Revoked because it was already rotated: presenting it again means it was stolen or replayed.
    ReuseDetected
}

// The time-dependent refresh-token rules, kept apart from HTTP and EF Core.
public sealed class RefreshTokenRotation(IClock clock)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    // Revocation is checked before expiry, so a rotated token is reported as reuse even when expired.
    public RefreshTokenState Evaluate(RefreshToken token)
    {
        if (token.RevokedAt is not null)
        {
            return token.ReplacedByToken is not null
                ? RefreshTokenState.ReuseDetected
                : RefreshTokenState.Revoked;
        }

        return token.ExpiresAt <= clock.UtcNow
            ? RefreshTokenState.Expired
            : RefreshTokenState.Active;
    }

    // Revokes every token of a family; existing replacement links are kept.
    public void RevokeFamily(IEnumerable<RefreshToken> familyTokens)
    {
        var now = clock.UtcNow;

        foreach (var token in familyTokens)
            token.Revoke(now);
    }

    // Revokes the current token, links it to its replacement and issues the replacement
    // in the same family.
    public RefreshToken Rotate(RefreshToken current, string newTokenHash)
    {
        var now = clock.UtcNow;

        current.Revoke(now, newTokenHash);

        return new RefreshToken(
            newTokenHash,
            current.UserId,
            now.Add(Lifetime),
            current.FamilyId);
    }
}
