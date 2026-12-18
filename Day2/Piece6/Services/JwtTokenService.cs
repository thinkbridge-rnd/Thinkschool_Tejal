using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.IdentityModel.Tokens;
using Piece6.Models;

namespace Piece6.Services;

public sealed class JwtTokenService : IJwtTokenService
{
    private readonly IClock _clock;
    private readonly SigningCredentials _signingCredentials;// Used to sign the JWT token with the secret key
    private readonly string _issuer;
    private readonly string _audience;
    private readonly TimeSpan _expiry;

    public JwtTokenService(IConfiguration configuration, IClock clock)
    {
        _clock = clock;

            var secretKey = configuration["Jwt:SecretKey"]
                ?? throw new InvalidOperationException("JWT secret key is missing.");

        var keyBytes = Convert.FromBase64String(secretKey);

        if (keyBytes.Length != 32)
        {
            throw new InvalidOperationException(
                "JWT secret key must be exactly 32 bytes (256 bits).");
        }

        _signingCredentials = new SigningCredentials(
            new SymmetricSecurityKey(keyBytes),
            SecurityAlgorithms.HmacSha256);

        _issuer = configuration["Jwt:Issuer"]
            ?? throw new InvalidOperationException("JWT issuer is missing.");

        _audience = configuration["Jwt:Audience"]
            ?? throw new InvalidOperationException("JWT audience is missing.");

        var expiryMinutes = configuration.GetValue("Jwt:AccessTokenExpiryMinutes", 15);
        _expiry = TimeSpan.FromMinutes(expiryMinutes);
    }

    public AccessToken CreateAccessToken(User user)
    {
        var now = _clock.UtcNow;
        var expiresAt = now.Add(_expiry);

        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new Claim(JwtRegisteredClaimNames.Email, user.Email),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new Claim(JwtRegisteredClaimNames.Iat,
                now.ToUnixTimeSeconds().ToString(),
                ClaimValueTypes.Integer64)
        };

        var token = new JwtSecurityToken(
            issuer: _issuer,
            audience: _audience,
            claims: claims,
            notBefore: now.UtcDateTime,
            expires: expiresAt.UtcDateTime,
            signingCredentials: _signingCredentials);

        var tokenString = new JwtSecurityTokenHandler().WriteToken(token);

        return new AccessToken(tokenString, expiresAt);
    }
}
