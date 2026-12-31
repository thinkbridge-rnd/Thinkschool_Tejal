using Piece2.Models;

namespace Piece2.Caching;

// What HybridCache stores for one page of GET /api/quotes: plain data that survives a
// serialization round trip, unlike the Quote entity (private constructor and setters).
public sealed record CachedQuotesPage(
    int TotalCount,
    IReadOnlyList<CachedQuoteItem> Items);

// The JSON of a Quote in GET /api/quotes. Property names and order are part of the API contract.
// CreatedBy is left out on purpose: it is never sent to clients, so it is not cached either.
public sealed record CachedQuoteItem(
    Guid Id,
    string Author,
    string Text,
    bool IsDeleted,
    DateTime? CreatedAt,
    string? Tag,
    string? Category)
{
    public static CachedQuoteItem From(Quote quote) => new(
        quote.Id,
        quote.Author,
        quote.Text,
        quote.IsDeleted,
        quote.CreatedAt,
        quote.Tag,
        quote.Category);
}
