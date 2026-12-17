using Microsoft.EntityFrameworkCore;
using Piece1.Data;
using Piece1.Dtos;
using Piece1.Models;

namespace Piece1;

// Runs each query once so its SQL appears in the log. Started with "--queries".
public static class QueryDemo
{
    public static async Task RunAsync()
    {
        // Empty options, so AppDbContext uses its fallback database and SQL logging.
        await using var context = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().Options);

        await context.Database.EnsureCreatedAsync();
        await SeedIfEmptyAsync(context);

        await EntityQueryAsync(context);
        await ProjectionQueryAsync(context);
        await FilterInMemoryAsync(context, "Author 9999");
        await FilterInSqlAsync(context, "Author 9999");
        await UntranslatableFilterAsync(context);
    }

    // Part 1: the list only needs Id and Author, but this loads every column.
    private static async Task EntityQueryAsync(AppDbContext context)
    {
        PrintTitle("1. Whole entity");

        List<Quote> quotes = await context.Quotes
            .AsNoTracking()
            .OrderBy(q => q.Id)
            .ToListAsync();

        Console.WriteLine($"Rows: {quotes.Count}");
        Console.WriteLine($"First: {quotes[0].Id}, {quotes[0].Author}");
        Console.WriteLine(
            $"Characters loaded: {quotes.Sum(q => q.Author.Length + q.Text.Length)}");
    }

    private static async Task ProjectionQueryAsync(AppDbContext context)
    {
        PrintTitle("2. DTO projection");

        List<QuoteSummaryDto> quotes = await context.Quotes
            .OrderBy(q => q.Id)
            .Select(q => new QuoteSummaryDto(q.Id, q.Author))
            .ToListAsync();

        Console.WriteLine($"Rows: {quotes.Count}");
        Console.WriteLine($"First: {quotes[0].Id}, {quotes[0].Author}");
        Console.WriteLine(
            $"Characters loaded: {quotes.Sum(q => q.Author.Length)}");
    }

    // Part 2: the mistake. ToListAsync() runs the query before Where() is applied.
    private static async Task FilterInMemoryAsync(
        AppDbContext context, string author)
    {
        PrintTitle("3. Filter in memory (mistake)");

        List<Quote> allQuotes = await context.Quotes
            .AsNoTracking()
            .ToListAsync();

        List<Quote> matches = allQuotes
            .Where(q => q.Author == author)
            .ToList();

        Console.WriteLine(
            $"Rows loaded: {allQuotes.Count}, rows needed: {matches.Count}");
    }

    // The fix: Where() comes before ToListAsync(), so it becomes part of the SQL.
    private static async Task FilterInSqlAsync(
        AppDbContext context, string author)
    {
        PrintTitle("4. Filter in SQL (fixed)");

        List<Quote> matches = await context.Quotes
            .AsNoTracking()
            .Where(q => q.Author == author)
            .ToListAsync();

        Console.WriteLine(
            $"Rows loaded: {matches.Count}, rows needed: {matches.Count}");
    }

    // EF Core cannot turn IsLong() into SQL, so it throws instead of loading every row.
    private static async Task UntranslatableFilterAsync(AppDbContext context)
    {
        PrintTitle("5. Filter that cannot be translated");

        try
        {
            await context.Quotes
                .AsNoTracking()
                .Where(q => IsLong(q.Text))
                .ToListAsync();
        }
        catch (InvalidOperationException ex)
        {
            Console.WriteLine($"{ex.GetType().Name}: {ex.Message}");
        }
    }

    private static bool IsLong(string text) => text.Length > 32;

    // Adds sample rows to a new database. Existing data is never changed.
    private static async Task SeedIfEmptyAsync(AppDbContext context)
    {
        if (await context.Quotes.AnyAsync())
            return;

        // Same database, but without logging thousands of INSERT statements.
        await using var seedContext = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>()
                .UseSqlite(context.Database.GetConnectionString())
                .Options);

        seedContext.Quotes.AddRange(Enumerable.Range(1, 10_000)
            .Select(i => new Quote
            {
                Author = $"Author {i}",
                Text = $"This is sample quote number {i}."
            }));

        await seedContext.SaveChangesAsync();
    }

    private static void PrintTitle(string title) =>
        Console.WriteLine($"\n===== {title} =====");
}
