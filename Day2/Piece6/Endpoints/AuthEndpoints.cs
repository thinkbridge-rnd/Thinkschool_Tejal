
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Piece6.Data;
using Piece6.Services;

namespace Piece6.Endpoints;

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
            CancellationToken ct) =>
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

            var refreshToken = Convert.ToBase64String(
                RandomNumberGenerator.GetBytes(64));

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

        return app;
    }
}

public sealed record LoginRequest(string Email, string Password);
