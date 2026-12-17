
namespace Piece7.Models;

public sealed class RefreshToken
{
    private RefreshToken() { }

    public Guid Id { get; private set; } = Guid.NewGuid();

    // Stores the SHA-256 hash, never the original refresh token.
    public string Token { get; private set; } = string.Empty;

    public Guid UserId { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    // Stores the hash of the replacement refresh token.
    public string? ReplacedByToken { get; private set; }

    // Groups all rotated tokens from one login session.
    public Guid FamilyId { get; private set; }

    public RefreshToken(
        string token,
        Guid userId,
        DateTimeOffset expiresAt,
        Guid familyId)
    {
        Token = token;
        UserId = userId;
        ExpiresAt = expiresAt;
        FamilyId = familyId;
    }

    public void Revoke(
     DateTimeOffset revokedAt,
     string? replacedByToken = null)
    {
        RevokedAt = revokedAt;

        if (replacedByToken is not null)
        {
            ReplacedByToken = replacedByToken;
        }
    }
}
