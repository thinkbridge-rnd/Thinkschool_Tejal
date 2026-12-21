    namespace Piece2.Queries;

    // One row of the Latest Quotes feed: only what the screen shows.
    // CreatedAt is UTC; null for legacy quotes created before it was tracked.
    public sealed record LatestQuoteItem(
        Guid Id,
        string Author,
        string Text,
        DateTime? CreatedAt);
