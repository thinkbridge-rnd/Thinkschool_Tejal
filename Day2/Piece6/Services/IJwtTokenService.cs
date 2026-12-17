using Piece6.Models;

namespace Piece6.Services;

public interface IJwtTokenService
{
    AccessToken CreateAccessToken(User user);
}

public sealed record AccessToken(string Token, DateTimeOffset ExpiresAt);
