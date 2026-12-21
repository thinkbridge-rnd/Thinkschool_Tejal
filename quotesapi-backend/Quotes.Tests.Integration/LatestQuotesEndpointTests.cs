using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Piece2.Models;
using Quotes.Tests.Integration.Infrastructure;

namespace Quotes.Tests.Integration;

// GET /api/quotes/latest (read side) against SQL Server, plus checks that the
// existing quote endpoints still return exactly the same JSON shapes.
[Collection(SqlServerCollection.Name)]
public class LatestQuotesEndpointTests(SqlServerContainerFixture sqlServer)
{
    private static readonly DateTime BaseTime = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private sealed record LatestItemDto(Guid Id, string Author, string Text, DateTime? CreatedAt);

    private sealed record LatestPageDto(
        int Page, int Size, int TotalCount, int TotalPages, List<LatestItemDto> Items);

    // Inserts quotes directly so CreatedAt, legacy (null) CreatedAt and soft delete
    // can be arranged exactly. Returns the ids in the order given.
    private static Task<List<Guid>> SeedAsync(
        QuotesApiFactory factory, params (string Text, DateTime? CreatedAt, bool Deleted)[] quotes) =>
        factory.WithDbAsync(async db =>
        {
            var ids = new List<Guid>();

            foreach (var (text, createdAt, deleted) in quotes)
            {
                var quote = ((QuoteCreationResult.Success)
                    Quote.Create("Author", text, "internal:seed", createdAt ?? BaseTime)).Value;

                if (deleted)
                    quote.SoftDelete();

                db.Quotes.Add(quote);

                if (createdAt is null)
                    db.Entry(quote).Property(q => q.CreatedAt).CurrentValue = null;

                ids.Add(quote.Id);
            }

            await db.SaveChangesAsync();
            return ids;
        });

    [Fact]
    public async Task GetLatest_EmptyDatabaseWithoutToken_Returns200AndEmptyDefaultPage()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();

        // Act: no Authorization header.
        var response = await client.GetAsync("/api/quotes/latest");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var page = (await response.Content.ReadFromJsonAsync<LatestPageDto>())!;
        page.Should().BeEquivalentTo(new { Page = 1, Size = 20, TotalCount = 0, TotalPages = 0 });
        page.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task GetLatest_ReaderToken_Returns200()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();
        var token = (await client.LoginAsync(Accounts.Reader)).AccessToken;

        // Act
        var response = await client.SendAsync(HttpMethod.Get, "/api/quotes/latest", token);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GetLatest_MixedQuotes_NewestFirstLegacyLastAndDeletedExcluded()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        var ids = await SeedAsync(factory,
            ("legacy", null, false),
            ("oldest", BaseTime, false),
            ("deleted newest", BaseTime.AddDays(10), true),
            ("newest", BaseTime.AddDays(2), false),
            ("middle", BaseTime.AddDays(1), false),
            ("deleted legacy", null, true));

        // Act
        var page = (await client.GetFromJsonAsync<LatestPageDto>("/api/quotes/latest?page=1&size=20"))!;

        // Assert
        page.TotalCount.Should().Be(4);
        page.TotalPages.Should().Be(1);
        page.Items.Select(i => i.Text).Should().Equal("newest", "middle", "oldest", "legacy");
        page.Items[^1].Id.Should().Be(ids[0]);
        page.Items[^1].CreatedAt.Should().BeNull();
        page.Items[0].CreatedAt.Should().Be(BaseTime.AddDays(2));
    }

    [Fact]
    public async Task GetLatest_SecondPage_ReturnsNextSliceAndTotals()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await SeedAsync(factory,
            ("day 0", BaseTime, false),
            ("day 1", BaseTime.AddDays(1), false),
            ("day 2", BaseTime.AddDays(2), false),
            ("day 3", BaseTime.AddDays(3), false),
            ("day 4", BaseTime.AddDays(4), false));

        // Act
        var page = (await client.GetFromJsonAsync<LatestPageDto>("/api/quotes/latest?page=2&size=2"))!;

        // Assert
        page.Should().BeEquivalentTo(new { Page = 2, Size = 2, TotalCount = 5, TotalPages = 3 });
        page.Items.Select(i => i.Text).Should().Equal("day 2", "day 1");
    }

    [Fact]
    public async Task GetLatest_EqualTimestampsAcrossPages_EachQuoteAppearsExactlyOnce()
    {
        // Arrange: SQL Server orders GUIDs differently from SQLite; paging must still be stable.
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        var ids = await SeedAsync(factory,
            ("a", BaseTime, false), ("b", BaseTime, false), ("c", BaseTime, false),
            ("d", null, false), ("e", null, false));

        // Act
        var seen = new List<Guid>();
        for (var p = 1; p <= 3; p++)
            seen.AddRange((await client.GetFromJsonAsync<LatestPageDto>(
                $"/api/quotes/latest?page={p}&size=2"))!.Items.Select(i => i.Id));

        // Assert
        seen.Should().OnlyHaveUniqueItems().And.BeEquivalentTo(ids);
    }

    [Theory]
    [InlineData("page=0&size=20", "page", "Page must be at least 1.")]
    [InlineData("page=-1", "page", "Page must be at least 1.")]
    [InlineData("size=0", "size", "Size must be between 1 and 100.")]
    [InlineData("page=1&size=101", "size", "Size must be between 1 and 100.")]
    public async Task GetLatest_InvalidPaging_Returns400ValidationProblem(
        string queryString, string field, string message)
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();

        // Act
        var response = await client.GetAsync($"/api/quotes/latest?{queryString}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        var problem = (await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>())!;
        problem.Status.Should().Be(400);
        problem.Errors.Should().ContainKey(field).WhoseValue.Should().Equal(message);
    }

    [Fact]
    public async Task GetLatest_ResponseJson_HasOnlyFeedFieldsAndUtcCreatedAt()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await SeedAsync(factory, ("text", BaseTime, false));

        // Act
        using var json = JsonDocument.Parse(await client.GetStringAsync("/api/quotes/latest"));

        // Assert
        json.RootElement.EnumerateObject().Select(p => p.Name).Should().Equal(
            "page", "size", "totalCount", "totalPages", "items");
        var item = json.RootElement.GetProperty("items")[0];
        item.EnumerateObject().Select(p => p.Name).Should().Equal(
            "id", "author", "text", "createdAt");
        item.GetProperty("createdAt").GetString().Should().Be("2026-01-01T12:00:00Z");
    }

    // ---------- existing endpoints keep their contracts ----------

    private static readonly string[] QuoteEntityFields =
        ["id", "author", "text", "isDeleted", "createdAt", "tag", "category"];

    [Fact]
    public async Task ExistingGetEndpoints_StillReturnFullQuoteShape()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        var ids = await SeedAsync(factory, ("text", BaseTime, false));

        // Act
        using var list = JsonDocument.Parse(await client.GetStringAsync("/api/quotes"));
        using var single = JsonDocument.Parse(await client.GetStringAsync($"/api/quotes/{ids[0]}"));

        // Assert
        list.RootElement.EnumerateObject().Select(p => p.Name).Should().Equal(
            "page", "size", "totalCount", "totalPages", "items");
        list.RootElement.GetProperty("size").GetInt32().Should().Be(10, "GET /api/quotes keeps its default size");
        list.RootElement.GetProperty("items")[0].EnumerateObject().Select(p => p.Name)
            .Should().BeEquivalentTo(QuoteEntityFields);
        single.RootElement.EnumerateObject().Select(p => p.Name)
            .Should().BeEquivalentTo(QuoteEntityFields);
    }

    [Fact]
    public async Task ExistingWriteEndpoints_StillWorkAlongsideLatestRoute()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();
        var token = (await client.LoginAsync(Accounts.Creator)).AccessToken;

        // Act + Assert: POST keeps 201 + Location + entity body, and shows up in the feed.
        var post = await client.SendAsync(HttpMethod.Post, "/api/quotes", token,
            new { author = "Ada", text = "First" });
        post.StatusCode.Should().Be(HttpStatusCode.Created);
        using var created = JsonDocument.Parse(await post.Content.ReadAsStringAsync());
        created.RootElement.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(QuoteEntityFields);
        var id = created.RootElement.GetProperty("id").GetGuid();
        post.Headers.Location!.ToString().Should().Be($"/api/quotes/{id}");

        var feed = (await client.GetFromJsonAsync<LatestPageDto>("/api/quotes/latest"))!;
        feed.Items.Select(i => i.Id).Should().Equal(id);

        // PUT still returns 200, DELETE still 204, and the deleted quote leaves the feed.
        (await client.SendAsync(HttpMethod.Put, $"/api/quotes/{id}", token,
            new { author = "Ada", text = "Changed" })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.SendAsync(HttpMethod.Delete, $"/api/quotes/{id}", token))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var after = (await client.GetFromJsonAsync<LatestPageDto>("/api/quotes/latest"))!;
        after.TotalCount.Should().Be(0);
        (await factory.WithDbAsync(db => db.Quotes.IgnoreQueryFilters().CountAsync()))
            .Should().Be(1, "delete is still a soft delete");
    }
}
