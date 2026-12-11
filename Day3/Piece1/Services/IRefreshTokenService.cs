namespace Piece1.Services;

public interface IRefreshTokenService
{
    string GenerateToken();

    string HashToken(string token);
}