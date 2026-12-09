using Microsoft.AspNetCore.Mvc;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Piece2.Data;
using Piece2.Services;
using Piece2.Models;
namespace Piece2.Endpoints;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(
        this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth");

        group.MapPost("/login", async (
            LoginRequest request,
            QuotesDbContext db,
            IJwtTokenService tokenService,
            IConfiguration configuration,
            CancellationToken ct,
            IRefreshTokenService refreshTokenService,
            IClock clock) =>
        {
            if (string.IsNullOrWhiteSpace(request.Email) ||
                string.IsNullOrWhiteSpace(request.Password))
            {
                return Results.BadRequest(new
                {
                    message = "Email and password are required."
                });
            }

            var email = request.Email.Trim().ToLowerInvariant();

            var user = await db.Users.FirstOrDefaultAsync(
                u => u.Email.ToLower() == email, ct);

            if (user is null ||
                !BCrypt.Net.BCrypt.Verify(
                    request.Password, user.PasswordHash))
            {
                return Results.Unauthorized();
            }

            var accessToken = tokenService.CreateAccessToken(user);

            var refreshToken = refreshTokenService.GenerateToken();

            var refreshTokenHash =
                refreshTokenService.HashToken(refreshToken);

            var now = clock.UtcNow;

            var refreshTokenRecord = new RefreshToken(
                refreshTokenHash,
                user.Id,
                now.AddDays(7),
                Guid.NewGuid());

            db.RefreshTokens.Add(refreshTokenRecord);

            await db.SaveChangesAsync(ct);

            var expiryMinutes = configuration.GetValue<int>(
                "Jwt:AccessTokenExpiryMinutes", 15);

            return Results.Ok(new
            {
                access_token = accessToken.Token,
                refresh_token = refreshToken,
                expires_in = expiryMinutes * 60
            });
        })
        .AllowAnonymous();


        group.MapPost("/refresh", async (
            RefreshRequest request,
            QuotesDbContext db,
            IRefreshTokenService refreshTokenService,
            IJwtTokenService tokenService,
            RefreshTokenRotation rotation,
            IConfiguration configuration,
            [FromServices] ILoggerFactory loggerFactory,
            CancellationToken ct) =>
        {
            var logger = loggerFactory.CreateLogger("Piece2.AuthEndpoints");
            if (string.IsNullOrWhiteSpace(request.RefreshToken))
                return Results.Unauthorized();

            await using var transaction =
                await db.Database.BeginTransactionAsync(ct);

            // 1. Hash the incoming refresh token.
            var tokenHash =
                refreshTokenService.HashToken(request.RefreshToken);

            // 2. Find its database record.
            var storedToken = await db.RefreshTokens
                .FirstOrDefaultAsync(t => t.Token == tokenHash, ct);

            if (storedToken is null)
                return Results.Unauthorized();

            // 3. Detect reuse of an already-replaced token, then check revocation and expiry.
            var state = rotation.Evaluate(storedToken);

            if (state == RefreshTokenState.ReuseDetected)
            {
                var familyTokens = await db.RefreshTokens
                    .Where(t => t.FamilyId == storedToken.FamilyId)
                    .ToListAsync(ct);

                rotation.RevokeFamily(familyTokens);

                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);

                logger.LogWarning(
                    "SECURITY EVENT: Refresh token reuse detected. " +
                    "UserId: {UserId}, FamilyId: {FamilyId}",
                    storedToken.UserId,
                    storedToken.FamilyId);

                return Results.Unauthorized();
            }

            // 4. Revoked (e.g. logged out) or expired.
            if (state != RefreshTokenState.Active)
                return Results.Unauthorized();

            // 5. Find the user.
            var user = await db.Users
                .FirstOrDefaultAsync(u => u.Id == storedToken.UserId, ct);

            if (user is null)
                return Results.Unauthorized();

            // 6. Generate new tokens.
            var accessToken = tokenService.CreateAccessToken(user);

            var newRefreshToken = refreshTokenService.GenerateToken();

            var newRefreshTokenHash =
                refreshTokenService.HashToken(newRefreshToken);

            // 7. Revoke the old token, record its replacement and
            // 8. issue the new token in the same family.
            var newTokenRecord = rotation.Rotate(storedToken, newRefreshTokenHash);

            db.RefreshTokens.Add(newTokenRecord);

            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            var expiryMinutes = configuration.GetValue<int>(
                "Jwt:AccessTokenExpiryMinutes", 15);

            return Results.Ok(new
            {
                access_token = accessToken.Token,
                refresh_token = newRefreshToken,
                expires_in = expiryMinutes * 60
            });
        })
        .AllowAnonymous();

        group.MapPost("/logout", async (
        LogoutRequest request,
        QuotesDbContext db,
        IRefreshTokenService refreshTokenService,
        IClock clock,
        CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.RefreshToken))
        return Results.BadRequest(new
        {
            message = "Refresh token is required."
        });

    var tokenHash =
        refreshTokenService.HashToken(request.RefreshToken);

    var storedToken = await db.RefreshTokens
        .FirstOrDefaultAsync(t => t.Token == tokenHash, ct);

    if (storedToken is not null && storedToken.RevokedAt is null)
    {
        storedToken.Revoke(clock.UtcNow);
        await db.SaveChangesAsync(ct);
    }

    return Results.NoContent();
})
.AllowAnonymous();

        return app;
    }
}

public sealed record LoginRequest(string Email, string Password);
public sealed record RefreshRequest(string RefreshToken);
public sealed record LogoutRequest(string RefreshToken);