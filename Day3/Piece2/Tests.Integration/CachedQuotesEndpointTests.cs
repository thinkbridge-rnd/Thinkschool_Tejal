using System.Data.Common;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Piece2.Data;
using Piece2.Models;

namespace Tests.Integration;

// GET /api/quotes through the real pipeline, HybridCache and SQLite.
public sealed class CachedQuotesEndpointTests : IAsyncLifetime
{
    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"piece2-cached-{Guid.NewGuid():N}.db");

    private readonly QuotesQueryCounter _queries = new();
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public Task InitializeAsync()
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Testing");
            b.UseSetting("Jwt:SecretKey", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
            b.UseSetting("ConnectionStrings:Quotes", $"Data Source={_dbPath}");
            b.ConfigureTestServices(services =>
                services.ConfigureDbContext<QuotesDbContext>(o => o.AddInterceptors(_queries)));
        });
        _client = _factory.CreateClient();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
    }

    [Fact]
    public async Task LoadedAndCachedResponses_AreExactlyTheJsonOfTheQuotes()
    {
        var expected = await SeedAndBuildExpectedJson(page: 1, size: 2);
        _queries.Reset();

        var loaded = await _client.GetAsync("/api/quotes?page=1&size=2");
        var queriesToLoad = _queries.Count;
        var cached = await _client.GetAsync("/api/quotes?page=1&size=2");

        loaded.StatusCode.Should().Be(HttpStatusCode.OK);
        cached.StatusCode.Should().Be(HttpStatusCode.OK);
        (await loaded.Content.ReadAsStringAsync()).Should().Be(expected);
        (await cached.Content.ReadAsStringAsync()).Should().Be(expected);
        cached.Content.Headers.ContentType.Should().Be(loaded.Content.Headers.ContentType);
        queriesToLoad.Should().Be(2, "a load is one count and one page query");
        _queries.Count.Should().Be(queriesToLoad, "the second response comes from the cache");
    }

    [Fact]
    public async Task CachedPage_DoesNotOpenTheProtectedEndpoint()
    {
        (await _client.GetAsync("/api/quotes")).StatusCode.Should().Be(HttpStatusCode.OK);

        (await _client.GetAsync("/api/quotes/protected"))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task InvalidPaging_Returns400EveryTimeWithoutQueryingQuotes()
    {
        _queries.Reset();

        for (var i = 0; i < 2; i++)
            (await _client.GetAsync("/api/quotes?page=0&size=101"))
                .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        _queries.Count.Should().Be(0);
    }

    // The contract before caching: the Quote entities themselves, serialized by ASP.NET Core.
    private async Task<string> SeedAndBuildExpectedJson(int page, int size)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();

        for (var i = 0; i < 3; i++)
        {
            var quote = ((QuoteCreationResult.Success)Quote.Create(
                $"Author {i}", "Text \"quoted\" <b> é", "internal:secret-owner",
                new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc).AddTicks(1234567))).Value;
            db.Quotes.Add(quote);
            db.Entry(quote).Property(q => q.Tag).CurrentValue = "wisdom";
            db.Entry(quote).Property(q => q.Category).CurrentValue = "classic";
        }

        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var active = db.Quotes.AsNoTracking().Where(q => !q.IsDeleted);
        var totalCount = await active.CountAsync();
        var items = await active.OrderBy(q => q.Id)
            .Skip((page - 1) * size).Take(size).ToListAsync();
        items.Should().HaveCount(size);

        return JsonSerializer.Serialize(new
        {
            page,
            size,
            totalCount,
            totalPages = (int)Math.Ceiling((double)totalCount / size),
            items
        }, _factory.Services.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions);
    }

    // Counts SELECTs on the Quotes table; background work reads other tables.
    private sealed class QuotesQueryCounter : DbCommandInterceptor
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public void Reset() => Volatile.Write(ref _count, 0);

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("FROM \"Quotes\""))
                Interlocked.Increment(ref _count);

            return ValueTask.FromResult(result);
        }
    }
}
