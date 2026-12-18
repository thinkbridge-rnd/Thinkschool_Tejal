using QuotesApi.Data;
using QuotesApi.Models;
using Microsoft.EntityFrameworkCore;
using System.Runtime.CompilerServices;


namespace QuotesApi.Repositories;


public class AuthorRepositories : IAuthorRepositories
{
    private readonly QuotesDbContext _context;
    public AuthorRepositories(QuotesDbContext context)
    {
        _context = context;
    }


    public async  Task<List<Author>> GetAuthorsAsync()
    {
        return await _context.Authors.AsNoTracking().ToListAsync();
    }

    // Single-query alternative to calling GetQuoteByAuthor once per author (N+1).
    // One flat LEFT JOIN (Authors -> Quotes via IX_Quotes_AuthorId), read as a stream:
    // one row per quote, plus one row with a null quote for an author without quotes.
    // Rows arrive ordered by author, so each author is yielded as soon as its rows end
    // and only that author's quotes are held in memory, never all of them at once.
    // The author name comes from a.Name: joining Authors again through q.Author.Name
    // made SQLite materialise all quotes, build a temporary index and sort them.
    public async IAsyncEnumerable<AuthorQuotesResponse> StreamAuthorsWithQuotesAsync(
        [EnumeratorCancellation] CancellationToken ct)
    {
        var rows = _context.Authors
            .AsNoTracking()
            .SelectMany(
                a => a.Quotes.DefaultIfEmpty(),
                (a, q) => new { AuthorId = a.Id, a.Name, QuoteId = (int?)q!.Id, q!.Text })
            .OrderBy(r => r.AuthorId)
            .ThenBy(r => r.QuoteId)
            .AsAsyncEnumerable();

        int currentId = 0;
        string? currentName = null;
        List<QuoteResponse>? quotes = null;

        await foreach (var r in rows.WithCancellation(ct))
        {
            if (quotes is null || r.AuthorId != currentId)
            {
                if (quotes is not null)
                    yield return new AuthorQuotesResponse(currentName!, quotes);

                currentId = r.AuthorId;
                currentName = r.Name;
                quotes = [];
            }

            if (r.QuoteId is int id)
                quotes.Add(new QuoteResponse(id, currentName!, r.Text));
        }

        if (quotes is not null)
            yield return new AuthorQuotesResponse(currentName!, quotes);
    }
}
