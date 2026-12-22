namespace Piece2.Models;

// The single source of truth for permission names.
// Internal JWTs carry them in the "scope" claim; Entra App Roles use the same values.
public static class Permissions
{
    // Create quotes, and update/delete the quotes you created.
    public const string QuotesWrite = "quotes.write";

    // Update/delete any quote, regardless of who created it.
    public const string QuotesAdmin = "quotes.admin";

    public static IReadOnlyCollection<string> All { get; } =
    [
        QuotesWrite,
        QuotesAdmin
    ];

    // Exact, case-sensitive match: "Quotes.Write" is not a known permission.
    public static bool IsKnown(string? name) =>
        name is not null && All.Contains(name, StringComparer.Ordinal);
}
