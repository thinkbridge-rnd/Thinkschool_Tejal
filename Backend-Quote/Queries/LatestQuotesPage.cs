namespace Piece2.Queries;

// One page of the Latest Quotes feed.
public sealed record LatestQuotesPage(
    int Page,
    int Size,
    int TotalCount,
    int TotalPages,
    IReadOnlyList<LatestQuoteItem> Items);
