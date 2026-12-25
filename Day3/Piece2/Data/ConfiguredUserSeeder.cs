using Microsoft.EntityFrameworkCore;
using Piece2.Models;

namespace Piece2.Data;

public enum SeedUserResult
{
    Disabled,             // SeedUser:Enabled is missing, false or not a valid boolean.
    DevelopmentPasswordRejected, // SeedUser:Password is the development password from this repository.
    MissingConfiguration, // Enabled, but SeedUser:Email or SeedUser:Password is empty.
    Created,              // New user created with a BCrypt hash and all permissions.
    PermissionsUpdated,   // User existed; missing permissions were granted.
    Unchanged             // User existed with every permission; nothing written.
}

// Creates one admin account from configuration (SeedUser:Email, SeedUser:Password,
// SeedUser:Enabled). Unlike DevelopmentUserSeeder it runs in any environment,
// including Production, but only when SeedUser:Enabled is true.
//
// Existing users: the stored password is never overwritten, so a password changed
// after seeding is not reset on every restart. Only missing permissions are added.
// The password and its hash are never logged.
public static class ConfiguredUserSeeder
{
    public const string SectionName = "SeedUser";

    // The seed account is the deployment's administrator.
    private static readonly IReadOnlyCollection<string> SeedPermissions = Permissions.All;

    public static async Task<SeedUserResult> SeedAsync(
        QuotesDbContext db,
        IConfiguration configuration,
        ILogger logger,
        CancellationToken ct = default,
        bool rejectDevelopmentPassword = false)
    {
        var section = configuration.GetSection(SectionName);

        // Parsed by hand: a malformed value disables seeding instead of crashing startup.
        if (!bool.TryParse(section["Enabled"], out var enabled) || !enabled)
        {
            logger.LogInformation("Seed user is disabled.");
            return SeedUserResult.Disabled;
        }

        var rawEmail = section["Email"];
        var password = section["Password"];

        if (string.IsNullOrWhiteSpace(rawEmail) || string.IsNullOrWhiteSpace(password))
        {
            logger.LogWarning(
                "Seed user is enabled but SeedUser:Email or SeedUser:Password is missing. No user was created.");
            return SeedUserResult.MissingConfiguration;
        }

        if (rejectDevelopmentPassword && DevelopmentUserSeeder.IsDevelopmentPassword(password))
        {
            logger.LogError(
                "SeedUser:Password is the development password from the repository. " +
                "It is allowed only in Development with SQLite. No user was created.");
            return SeedUserResult.DevelopmentPasswordRejected;
        }

        return await SeedRetry.RunAsync(db, () => CreateOrUpdateAsync(db, rawEmail, password, logger, ct));
    }

    private static async Task<SeedUserResult> CreateOrUpdateAsync(
        QuotesDbContext db,
        string rawEmail,
        string password,
        ILogger logger,
        CancellationToken ct)
    {
        // Same normalization and lookup as POST /api/auth/login.
        var email = rawEmail.Trim().ToLowerInvariant();

        var user = await db.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == email, ct);

        if (user is null)
        {
            user = new User(email, BCrypt.Net.BCrypt.HashPassword(password));

            foreach (var permission in SeedPermissions)
                user.GrantPermission(permission);

            db.Users.Add(user);
            await db.SaveChangesAsync(ct);

            logger.LogInformation("Seed user created.");
            return SeedUserResult.Created;
        }

        if (!BCrypt.Net.BCrypt.Verify(password, user.PasswordHash))
        {
            logger.LogWarning(
                "Seed user already exists and its password differs from SeedUser:Password. " +
                "The stored password was kept; the seeder never overwrites passwords.");
        }

        var missing = SeedPermissions
            .Except(user.Permissions.Select(p => p.Name))
            .ToList();

        if (missing.Count == 0)
        {
            logger.LogInformation("Seed user already exists; nothing to change.");
            return SeedUserResult.Unchanged;
        }

        foreach (var permission in missing)
            user.GrantPermission(permission);

        await db.SaveChangesAsync(ct);

        logger.LogInformation("Seed user already exists; granted missing permissions.");
        return SeedUserResult.PermissionsUpdated;
    }
}
