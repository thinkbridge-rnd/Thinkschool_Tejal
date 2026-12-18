
using QuotesApi.Data;
using QuotesApi.Models;
using Microsoft.EntityFrameworkCore;

namespace QuotesApi.Repositories;

public class QuoteRepositories : IQuoteRepositories
{
    private readonly QuotesDbContext _context;

    public QuoteRepositories(QuotesDbContext context)
    {
        _context = context;
    }

    public async Task<(List<QuoteResponse> items, int totalCount)> GetPagedAsync(
        int page, int size, CancellationToken ct)
    {
        var quotes = _context.Quotes.AsNoTracking();

        var totalCount = await quotes.CountAsync(ct);

        // Projection joins Authors in the same SQL query (no N+1).
        var items = await quotes
            .OrderBy(q => q.Id)
            .Skip((page - 1) * size)
            .Take(size)
            .Select(q => new QuoteResponse(q.Id, q.Author.Name, q.Text))
            .ToListAsync(ct);

        return (items, totalCount);
    }

    public async Task<QuoteResponse> AddAsync(
        string authorName, string text, CancellationToken ct)
    {
        // Week-1 compatibility: the request still carries the author as a name.
        // Reuse an existing author with that exact name, otherwise create one.
        var author = await _context.Authors
            .FirstOrDefaultAsync(a => a.Name == authorName, ct)
            ?? new Author { Name = authorName, Country = "Unknown" };

        var quote = new Quote
        {
            Author = author,
            Text = text,
            CreatedAt = DateTime.UtcNow
        };

        _context.Quotes.Add(quote);

        await _context.SaveChangesAsync(ct);

        return new QuoteResponse(quote.Id, author.Name, quote.Text);
    }

    public async Task<QuoteResponse?> GetByIdAsync(
        int id, CancellationToken ct)
    {
        return await _context.Quotes
            .AsNoTracking()
            .Where(q => q.Id == id)
            .Select(q => new QuoteResponse(q.Id, q.Author.Name, q.Text))
            .FirstOrDefaultAsync(ct);
    }

    public async Task<List<QuoteResponse>> GetQuoteByAuthor(int id, CancellationToken ct)
    {
        return await _context.Quotes
            .AsNoTracking()
            .Where(q => q.Author.Id == id)
            .Select(q => new QuoteResponse(q.Id, q.Author.Name, q.Text))
            .ToListAsync(ct);}

    public async Task<bool> DeleteAsync(
        int id, CancellationToken ct)
    {
        var quote = await _context.Quotes
            .FirstOrDefaultAsync(q => q.Id == id, ct);

        if (quote is null)
            return false;

        _context.Quotes.Remove(quote);

        await _context.SaveChangesAsync(ct);

        return true;
    }
}
