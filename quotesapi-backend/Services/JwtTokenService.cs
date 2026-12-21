using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Piece2.Configuration;
using Piece2.Models;

namespace Piece2.Services;

public sealed class JwtTokenService : IJwtTokenService
{
    private readonly IClock _clock;
    private readonly SigningCredentials _signingCredentials;
    private readonly string _issuer;
    private readonly string _audience;
    private readonly TimeSpan _expiry;

    // IOptions (not IOptionsMonitor): the key must stay the one JwtBearer validates with,
    // which is fixed at startup, so tokens are never signed with a reloaded key.
    public JwtTokenService(IOptions<JwtOptions> options, IClock clock)
    {
        _clock = clock;

        var jwt = options.Value;

        if (string.IsNullOrWhiteSpace(jwt.SecretKey))
            throw new InvalidOperationException("JWT secret key is missing.");

        var keyBytes = Convert.FromBase64String(jwt.SecretKey);

        if (keyBytes.Length != 32)
        {
            throw new InvalidOperationException(
                "JWT secret key must be exactly 32 bytes (256 bits).");
        }

        _signingCredentials = new SigningCredentials(
            new SymmetricSecurityKey(keyBytes),
            SecurityAlgorithms.HmacSha256);

        _issuer = string.IsNullOrWhiteSpace(jwt.Issuer)
            ? throw new InvalidOperationException("JWT issuer is missing.")
            : jwt.Issuer;

        _audience = string.IsNullOrWhiteSpace(jwt.Audience)
            ? throw new InvalidOperationException("JWT audience is missing.")
            : jwt.Audience;

        _expiry = jwt.AccessTokenLifetime;
    }

    public AccessToken CreateAccessToken(User user)
    {
        var now = _clock.UtcNow;
        var expiresAt = now.Add(_expiry);

        var claims = new List<Claim>
        {
            new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new Claim(JwtRegisteredClaimNames.Email, user.Email),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new Claim(JwtRegisteredClaimNames.Iat,
                now.ToUnixTimeSeconds().ToString(),
                ClaimValueTypes.Integer64)
        };

        // The user's database permissions, as one space-separated "scope" claim
        // (OAuth 2.0 convention, e.g. "quotes.admin quotes.write").
        // Users without permissions get no scope claim at all.
        if (user.Permissions.Count > 0)
        {
            var scope = string.Join(' ', user.Permissions
                .Select(permission => permission.Name)
                .Order(StringComparer.Ordinal));

            claims.Add(new Claim("scope", scope));
        }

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
