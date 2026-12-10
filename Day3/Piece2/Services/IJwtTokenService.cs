using Piece2.Models;

namespace Piece2.Services;

public interface IJwtTokenService
{
    AccessToken CreateAccessToken(User user);
}

public sealed record AccessToken(string Token, DateTimeOffset ExpiresAt);
