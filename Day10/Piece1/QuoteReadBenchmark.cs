using BenchmarkDotNet.Attributes;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Piece1.Data;
using Piece1.Models;

namespace Piece1.Benchmarks;

[MemoryDiagnoser]
public class QuoteReadBenchmark
{
    private SqliteConnection _connection = null!;

    private DbContextOptions<AppDbContext> _options = null!;

    [GlobalSetup]
    public async Task Setup()
    {
        // Create an in-memory SQLite database.
        _connection = new SqliteConnection(
            "Data Source=:memory:");

        await _connection.OpenAsync();

        _options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection)
            .Options;

        // Create database and insert 10,000 records.
        await using var context = new AppDbContext(_options);

        await context.Database.EnsureCreatedAsync();

        var quotes = Enumerable.Range(1, 10_000)
            .Select(i => new Quote
            {
                Author = $"Author {i}",
                Text = $"This is sample quote number {i}."
            });

        await context.Quotes.AddRangeAsync(quotes);

        await context.SaveChangesAsync();

        Console.WriteLine(
            $"Seeded records: {await context.Quotes.CountAsync()}");
    }

    [Benchmark(Baseline = true)]
    public async Task<int> Tracking()
    {
        await using var context = new AppDbContext(_options);

        var quotes = await context.Quotes.ToListAsync();

        return quotes.Count;
    }

    [Benchmark]
    public async Task<int> NoTracking()
    {
        await using var context = new AppDbContext(_options);

        var quotes = await context.Quotes
            .AsNoTracking()
            .ToListAsync();

        return quotes.Count;
    }

    [GlobalCleanup]
    public async Task Cleanup()
    {
        await _connection.DisposeAsync();
    }
}