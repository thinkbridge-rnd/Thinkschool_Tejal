using Microsoft.EntityFrameworkCore;
using Piece2.Models;

namespace Piece2.Data;

// Creates the development accounts and makes their permissions match the table below.
// Called from Program.cs in the Development environment only.
public static class DevelopmentUserSeeder
{
    // Shared development password (same as the original seed user). Never logged or returned.
    private const string Password = "Test@12345";

    // Email → exact permissions the account must have.
    private static readonly Dictionary<string, string[]> Accounts = new()
    {
        // Original development account, kept so existing docs and scripts still work.
        ["test@piece7.local"] = [],

        ["reader@piece2.local"] = [],
        ["creator@piece2.local"] = [Permissions.QuotesWrite],
        ["admin@piece2.local"] = [Permissions.QuotesWrite, Permissions.QuotesAdmin]
    };

    public static async Task SeedAsync(QuotesDbContext db, CancellationToken ct = default)
    {
        foreach (var (email, wanted) in Accounts)
        {
            // Permissions are an owned collection, so they load together with the user.
            var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email, ct);

            if (user is null)
            {
                user = new User(email, BCrypt.Net.BCrypt.HashPassword(Password));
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

        await db.SaveChangesAsync(ct);
    }
}
