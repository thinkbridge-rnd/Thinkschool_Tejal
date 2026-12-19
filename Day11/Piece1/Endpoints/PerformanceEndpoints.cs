namespace QuotesApi.Endpoints;

using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Routing;
using System.Diagnostics;

public static class PerformanceEndpoints
{

    public static IEndpointRouteBuilder MapPerformanceEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/performance");

        group.MapGet("/author/slow", async (IQuoteRepositories quoteRepo, IAuthorRepositories authorRepo) =>
        {
            var authors = await authorRepo.GetAuthorsAsync();
            var result = new List<object>();

            foreach (var author in authors)
            {
                var quotes = await quoteRepo.GetQuoteByAuthor(author.Id, CancellationToken.None);
                result.Add(
                    new
                    {
                        Author = author.Name,
                        Quotes = quotes
                    }
                );


            }

            return Results.Ok(result);
        });

        // Optimized: one SQL query for all authors and their quotes (no per-author loop),
        // streamed: the JSON array is written author by author as rows are read.
        group.MapGet("/author/fast", (IAuthorRepositories authorRepo, CancellationToken ct) =>
            Results.Ok(authorRepo.StreamAuthorsWithQuotesAsync(ct)));

        // Dapper counterpart of /author/fast for benchmarking: same SQL, same streamed
        // response, run with Dapper's unbuffered reader on the DbContext's connection.
        group.MapGet("/author/dapper", (IAuthorDapperRepositories authorRepo, CancellationToken ct) =>
            Results.Ok(authorRepo.StreamAuthorsWithQuotesAsync(ct)));

         group.MapGet("/quotes/by-date", async (
    DateTime startDate,
    DateTime endDate,
    QuotesDbContext dbContext) =>
{
    var stopwatch = Stopwatch.StartNew();

    var quotes = await dbContext.Quotes
        .AsNoTracking()
        .Where(q => q.CreatedAt >= startDate &&
                    q.CreatedAt <= endDate)
        .Select(q => new
        {
            q.Id,
            q.Text,
            q.CreatedAt,
            Author = q.Author.Name
        })
        .ToListAsync();

    stopwatch.Stop();

    return Results.Ok(new
    {
        Count = quotes.Count,
        ElapsedMilliseconds = stopwatch.ElapsedMilliseconds,
        Quotes = quotes
    });
});

        return app;

    }

}