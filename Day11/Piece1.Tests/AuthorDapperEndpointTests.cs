using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Piece1.Tests.Infrastructure;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Repositories;

namespace Piece1.Tests;

// GET /api/performance/author/dapper must return exactly what the EF Core
// GET /api/performance/author/fast returns: same JSON bytes, same order, same shape.
public sealed class AuthorDapperEndpointTests(PerfApiFactory factory) : IClassFixture<PerfApiFactory>
{
    private const string EfUrl = "/api/performance/author/fast";
    private const string DapperUrl = "/api/performance/author/dapper";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Dapper_response_is_byte_identical_to_ef_response()
    {
        var client = factory.CreateClient();

        var ef = await GetBodyAsync(client, EfUrl);
        var dapper = await GetBodyAsync(client, DapperUrl);

        Assert.Equal(ef, dapper);
    }

    [Fact]
    public async Task Dapper_returns_every_seeded_author_and_quote_in_id_order()
    {
        var client = factory.CreateClient();

        var actual = Deserialize(await GetBodyAsync(client, DapperUrl));
        var expected = await LoadExpectedAsync(factory);

        Assert.Equal(500, actual.Count);
        Assert.Equal(10_000, actual.Sum(a => a.Quotes.Count));
        AssertSameAuthors(expected, actual);
    }

    [Fact]
    public async Task Dapper_json_uses_the_existing_property_names()
    {
        var client = factory.CreateClient();

        using var doc = JsonDocument.Parse(await GetBodyAsync(client, DapperUrl));

        Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
        var author = doc.RootElement[0];
        Assert.Equal(["author", "quotes"], author.EnumerateObject().Select(p => p.Name));
        Assert.Equal(["id", "author", "text"], author.GetProperty("quotes")[0].EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public async Task Dapper_honours_an_already_cancelled_token()
    {
        using var scope = factory.Services.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<IAuthorDapperRepositories>();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var yielded = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in repo.StreamAuthorsWithQuotesAsync(cts.Token))
                yielded++;
        });
        Assert.Equal(0, yielded);
    }

    [Fact]
    public async Task Dapper_stops_reading_when_cancelled_mid_stream()
    {
        using var scope = factory.Services.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<IAuthorDapperRepositories>();
        using var cts = new CancellationTokenSource();

        // The repository loop never checks the token itself, so the exception can
        // only come from Dapper passing it on to the data reader.
        var yielded = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in repo.StreamAuthorsWithQuotesAsync(cts.Token))
            {
                yielded++;
                cts.Cancel();
            }
        });
        Assert.Equal(1, yielded);
    }

    [Fact]
    public async Task Authors_without_quotes_get_an_empty_array_in_both_endpoints()
    {
        // Its own factory and temp database: the shared fixture keeps the pristine seed.
        using var isolated = new PerfApiFactory();
        var client = isolated.CreateClient();

        const int middleAuthorId = 250;
        const string newAuthorName = "Zero Quotes Author";
        using (var scope = isolated.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
            // One author in the middle of the ordering loses its quotes, and one new
            // author (the highest Id, so last) never had any.
            await db.Quotes.Where(q => q.AuthorId == middleAuthorId).ExecuteDeleteAsync();
            db.Authors.Add(new Author { Name = newAuthorName, Country = "Nowhere" });
            await db.SaveChangesAsync();
        }

        var efBody = await GetBodyAsync(client, EfUrl);
        var dapperBody = await GetBodyAsync(client, DapperUrl);
        Assert.Equal(efBody, dapperBody);

        var actual = Deserialize(dapperBody);
        AssertSameAuthors(await LoadExpectedAsync(isolated), actual);

        Assert.Equal(501, actual.Count);
        Assert.Equal(9_980, actual.Sum(a => a.Quotes.Count));
        Assert.Empty(actual[middleAuthorId - 1].Quotes);
        Assert.Equal(newAuthorName, actual[^1].Author);
        Assert.Empty(actual[^1].Quotes);

        // Present as "quotes": [] rather than missing or null.
        using var doc = JsonDocument.Parse(dapperBody);
        var last = doc.RootElement[doc.RootElement.GetArrayLength() - 1].GetProperty("quotes");
        Assert.Equal(JsonValueKind.Array, last.ValueKind);
        Assert.Equal(0, last.GetArrayLength());
    }

    private static async Task<string> GetBodyAsync(HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    private static List<AuthorQuotesResponse> Deserialize(string body) =>
        JsonSerializer.Deserialize<List<AuthorQuotesResponse>>(body, Web)!;

    // Built straight from the tables, independent of both repositories.
    private static async Task<List<AuthorQuotesResponse>> LoadExpectedAsync(PerfApiFactory f)
    {
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();

        var authors = await db.Authors.AsNoTracking()
            .OrderBy(a => a.Id)
            .Select(a => new
            {
                a.Name,
                Quotes = a.Quotes.OrderBy(q => q.Id).Select(q => new { q.Id, q.Text }).ToList()
            })
            .ToListAsync();

        return authors
            .Select(a => new AuthorQuotesResponse(
                a.Name, a.Quotes.Select(q => new QuoteResponse(q.Id, a.Name, q.Text)).ToList()))
            .ToList();
    }

    private static void AssertSameAuthors(
        List<AuthorQuotesResponse> expected, List<AuthorQuotesResponse> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            Assert.Equal(expected[i].Author, actual[i].Author);
            // Records compare by value: Id, Author and Text, in order.
            Assert.Equal(expected[i].Quotes, actual[i].Quotes);
        }
    }
}
