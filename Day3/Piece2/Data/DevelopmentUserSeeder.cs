using Microsoft.EntityFrameworkCore;
using Piece2.Models;

namespace Piece2.Data;

// Creates the development accounts and makes their permissions match the table below.
//   SeedAsync:           Development with SQLite, and tests. All four accounts, with the password below.
//   SeedConfiguredAsync: everywhere else, and only when DevelopmentUsers:Enabled is true.
//                        The three non-admin accounts, with DevelopmentUsers:Password (a secret).
//                        The admin comes from ConfiguredUserSeeder, with its own password.
// An existing account always keeps its password.
public static class DevelopmentUserSeeder
{
    public const string SectionName = "DevelopmentUsers";

    private const string AdminEmail = "admin@piece2.local";

    // Shared development password (same as the original seed user). Never logged or returned.
    private const string Password = "Test@12345";

    // Email → exact permissions the account must have.
    private static readonly Dictionary<string, string[]> Accounts = new()
    {
        // Original development account, kept so existing docs and scripts still work.
        ["test@piece7.local"] = [],

        ["reader@piece2.local"] = [],
        ["creator@piece2.local"] = [Permissions.QuotesWrite],
        [AdminEmail] = [Permissions.QuotesWrite, Permissions.QuotesAdmin]
    };

    // The password above is public to everyone who can read the repository.
    internal static bool IsDevelopmentPassword(string password) =>
        string.Equals(password.Trim(), Password, StringComparison.Ordinal);

    public static Task SeedAsync(QuotesDbContext db, CancellationToken ct = default) =>
        SeedAccountsAsync(db, Accounts, Password, ct);

    // Returns true when the accounts exist afterwards, false when nothing was done.
    public static async Task<bool> SeedConfiguredAsync(
        QuotesDbContext db,
        IConfiguration configuration,
        ILogger logger,
        CancellationToken ct = default)
    {
        var section = configuration.GetSection(SectionName);

        // Parsed by hand, like SeedUser:Enabled: a malformed value means disabled.
        if (!bool.TryParse(section["Enabled"], out var enabled) || !enabled)
        {
            logger.LogInformation("Development users are disabled.");
            return false;
        }

        var password = section["Password"];

        if (string.IsNullOrWhiteSpace(password))
        {
            logger.LogWarning(
                "Development users are enabled but DevelopmentUsers:Password is missing. No user was created.");
            return false;
        }

        if (IsDevelopmentPassword(password))
        {
            logger.LogError(
                "DevelopmentUsers:Password is the development password from the repository. " +
                "It is allowed only in Development with SQLite. No user was created.");
            return false;
        }

        await SeedAccountsAsync(
            db, Accounts.Where(account => account.Key != AdminEmail), password, ct);

        logger.LogInformation("Development users are up to date.");
        return true;
    }

    private static Task SeedAccountsAsync(
        QuotesDbContext db,
        IEnumerable<KeyValuePair<string, string[]>> accounts,
        string password,
        CancellationToken ct) =>
        SeedRetry.RunAsync(db, () => CreateOrUpdateAsync(db, accounts, password, ct));

    private static async Task<int> CreateOrUpdateAsync(
        QuotesDbContext db,
        IEnumerable<KeyValuePair<string, string[]>> accounts,
        string password,
        CancellationToken ct)
    {
        foreach (var (email, wanted) in accounts)
        {
            // Permissions are an owned collection, so they load together with the user.
            var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email, ct);

            if (user is null)
            {
                user = new User(email, BCrypt.Net.BCrypt.HashPassword(password));
                db.Users.Add(user);
            }

            // Remove permissions the account should not have...
            var current = user.Permissions.Select(p => p.Name).ToList();

            foreach (var extra in current.Except(wanted))
                user.RevokePermission(extra);

            // ...and add the missing ones. Existing ones are left alone, so no duplicates.
            foreach (var missing in wanted.Except(current))
                user.GrantPermission(missing);
        }

        return await db.SaveChangesAsync(ct);
    }
}
