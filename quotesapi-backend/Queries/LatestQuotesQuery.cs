namespace Piece2.Queries;

// Read-side input for the Latest Quotes feed (GET /api/quotes/latest).
public sealed record LatestQuotesQuery(int Page, int Size)
{
    public const int DefaultPage = 1;
    public const int DefaultSize = 20;
    public const int MaxSize = 100;

    // Same rules and messages as GET /api/quotes. Empty when the query is valid.
    public Dictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();

        if (Page < 1)
            errors["page"] = ["Page must be at least 1."];

        if (Size < 1 || Size > MaxSize)
            errors["size"] = [$"Size must be between 1 and {MaxSize}."];

        return errors;
    }
}
