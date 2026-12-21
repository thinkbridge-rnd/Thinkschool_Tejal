using Microsoft.EntityFrameworkCore;
using Piece2.Data;

namespace Piece2.Queries;

// Read side (CQRS): queries QuotesDbContext directly and projects straight into the
// screen's DTO. No Quote entities are loaded or tracked, and the write-side
// repository is not involved.
public sealed class LatestQuotesQueryHandler(QuotesDbContext db)
{
    public async Task<LatestQuotesPage> HandleAsync(
        LatestQuotesQuery query,
        CancellationToken ct)
    {
        if (query.Validate().Count > 0)
            throw new ArgumentException(
                $"Invalid paging: page {query.Page}, size {query.Size}.", nameof(query));

        var activeQuotes = db.Quotes
            .AsNoTracking()
            .Where(quote => !quote.IsDeleted);

        var totalCount = await activeQuotes.CountAsync(ct);
        var totalPages = (int)Math.Ceiling((double)totalCount / query.Size);

        // long: a very large page number must not overflow into a negative Skip.
        var skip = (long)(query.Page - 1) * query.Size;

        if (skip >= totalCount)
            return new LatestQuotesPage(query.Page, query.Size, totalCount, totalPages, []);

        var items = await activeQuotes
            // Newest first; legacy quotes without CreatedAt go last.
            .OrderBy(quote => quote.CreatedAt == null)
            .ThenByDescending(quote => quote.CreatedAt)
            // Tie-breaker so paging is stable when timestamps are equal (or both null).
            .ThenByDescending(quote => quote.Id)
            .Skip((int)skip)
            .Take(query.Size)
            .Select(quote => new LatestQuoteItem(
                quote.Id,
                quote.Author,
                quote.Text,
                // Stored values are UTC; mark them so JSON carries the "Z" suffix.
                quote.CreatedAt == null
                    ? null
                    : DateTime.SpecifyKind(quote.CreatedAt.Value, DateTimeKind.Utc)))
            .ToListAsync(ct);

        return new LatestQuotesPage(query.Page, query.Size, totalCount, totalPages, items);
    }
}
