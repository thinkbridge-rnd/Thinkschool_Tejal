using BenchmarkDotNet.Running;
using Microsoft.EntityFrameworkCore;
using Piece1;
using Piece1.Benchmarks;
using Piece1.Data;

// "dotnet run -- --sql" runs one query and prints its SQL instead of benchmarking.
if (args.Contains("--sql"))
{
    // Empty options, so AppDbContext uses its own fallback configuration.
    await using var context = new AppDbContext(
        new DbContextOptionsBuilder<AppDbContext>().Options);

    await context.Database.EnsureCreatedAsync();

    var id = 1;
    var quote = await context.Quotes
        .AsNoTracking()
        .FirstOrDefaultAsync(q => q.Id == id);

    Console.WriteLine($"Found: {quote?.Author ?? "no quote"}");
    return;
}

// "dotnet run -- --queries" compares projection and filtering, and prints the SQL.
if (args.Contains("--queries"))
{
    await QueryDemo.RunAsync();
    return;
}

BenchmarkRunner.Run<QuoteReadBenchmark>();