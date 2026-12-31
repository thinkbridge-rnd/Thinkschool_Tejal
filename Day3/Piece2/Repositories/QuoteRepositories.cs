
using System.Diagnostics;
using Piece2.Data;
using Piece2.Models;
using Piece2.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Piece2.Repositories;

public class QuoteRepositories : IQuoteRepositories
{
    private readonly QuotesDbContext _context;
    private readonly ILogger<QuoteRepositories> _logger;

    public QuoteRepositories(
        QuotesDbContext context,
        ILogger<QuoteRepositories> logger)
    {
        _context = context;
        _logger = logger;
    }

    public async Task<(List<Quote> items, int totalCount)> GetPagedAsync(
        int page, int size, CancellationToken ct)
    {
        _logger.LogInformation(
            "Querying active quotes from database for page {Page}, size {PageSize}",
            page, size);

        var stopwatch = Stopwatch.StartNew();

        var quotes = _context.Quotes
            .AsNoTracking()
            .Where(quote => !quote.IsDeleted);

        var totalCount = await quotes.CountAsync(ct);

        var items = await quotes
            .OrderBy(q => q.Id)
            .Skip((page - 1) * size)
            .Take(size)
            .ToListAsync(ct);

        _logger.LogInformation(
            "Database query returned {ItemCount} quotes ({TotalCount} active) in {ElapsedMs} ms",
            items.Count, totalCount, stopwatch.ElapsedMilliseconds);

        return (items, totalCount);
    }

    public async Task<Quote> AddAsync(
        Quote quote, OutboxMessage outboxMessage, CancellationToken ct)
    {
        _context.Quotes.Add(quote);
        _context.OutboxMessages.Add(outboxMessage);

        // One SaveChanges is one transaction: the quote and its event are saved together or not at all.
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

    public async Task<List<Quote>?> GetByIdsAsync(IEnumerable<Guid> quoteIds,CancellationToken ct)
    {   
        if(quoteIds == null || !quoteIds.Any())
        {
            return null ;
        }
        

        var quotes = await _context.Quotes
            .AsNoTracking()
            .Where(q => quoteIds.Contains(q.Id) && !q.IsDeleted)
            .ToListAsync(ct);
        return quotes;
    }


    public async Task UpdateAsync(
        Quote quote, CancellationToken ct)
    {
        // GetByIdAsync returns untracked quotes, so attach this one and mark
        // only Author and Text as changed. CreatedBy and IsDeleted are never
        // written by an update.
        var entry = _context.Quotes.Attach(quote);

        entry.Property(q => q.Author).IsModified = true;
        entry.Property(q => q.Text).IsModified = true;

        await _context.SaveChangesAsync(ct);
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
