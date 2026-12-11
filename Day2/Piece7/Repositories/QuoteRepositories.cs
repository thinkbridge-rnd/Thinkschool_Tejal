
using Piece7.Data;
using Piece7.Models;
using Microsoft.EntityFrameworkCore;

namespace Piece7.Repositories;

public class QuoteRepositories : IQuoteRepositories
{
    private readonly QuotesDbContext _context;

    public QuoteRepositories(QuotesDbContext context)
    {
        _context = context;
    }

    public async Task<(List<Quote> items, int totalCount)> GetPagedAsync(
        int page, int size, CancellationToken ct)
    {
        var quotes = _context.Quotes
            .AsNoTracking()
            .Where(quote => !quote.IsDeleted);

        var totalCount = await quotes.CountAsync(ct);

        var items = await quotes
            .OrderBy(q => q.Id)
            .Skip((page - 1) * size)
            .Take(size)
            .ToListAsync(ct);

        return (items, totalCount);
    }

    public async Task<Quote> AddAsync(
        Quote quote, CancellationToken ct)
    {
        _context.Quotes.Add(quote);

        await _context.SaveChangesAsync(ct);

        return quote;
    }

    public async Task<Quote?> GetByIdAsync(
        Guid id, CancellationToken ct)
    {
        var quote = await _context.Quotes
            .AsNoTracking()
            .FirstOrDefaultAsync(
                q => q.Id == id && !q.IsDeleted,
                ct);

        return quote;
    }

    public async Task<bool> DeleteAsync(
        Guid id, CancellationToken ct)
    {
        var quote = await _context.Quotes
            .FirstOrDefaultAsync(
                q => q.Id == id && !q.IsDeleted,
                ct);

        if (quote is null)
            return false;

        quote.SoftDelete();

        await _context.SaveChangesAsync(ct);

        return true;
    }
}
