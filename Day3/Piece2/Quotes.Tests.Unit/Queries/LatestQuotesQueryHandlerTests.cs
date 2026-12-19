using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Piece2.Data;
using Piece2.Models;
using Piece2.Queries;

namespace Quotes.Tests.Unit.Queries;

// Runs the handler against a real (in-memory) SQLite database, so ordering, paging
// and the projection are checked as EF Core actually translates them.
public sealed class LatestQuotesQueryHandlerTests : IDisposable
{
    private static readonly DateTime BaseTime = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly List<string> _sql = [];

    public LatestQuotesQueryHandlerTests()
    {
        _connection.Open();

        using var db = CreateContext();
        db.Database.EnsureCreated();
    }

    public void Dispose() => _connection.Dispose();

    private QuotesDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<QuotesDbContext>()
            .UseSqlite(_connection)
            .LogTo(_sql.Add, [DbLoggerCategory.Database.Command.Name], LogLevel.Information)
            .Options);

    // Adds a quote. createdAt null makes a legacy quote (created before CreatedAt existed).
    private async Task<Guid> AddQuote(string text, DateTime? createdAt, bool deleted = false)
    {
        await using var db = CreateContext();

        var quote = ((QuoteCreationResult.Success)
            Quote.Create("Author", text, "internal:user-1", createdAt ?? BaseTime)).Value;

        if (deleted)
            quote.SoftDelete();

        db.Quotes.Add(quote);

        if (createdAt is null)
            db.Entry(quote).Property(q => q.CreatedAt).CurrentValue = null;

        await db.SaveChangesAsync();
        return quote.Id;
    }

    private async Task<LatestQuotesPage> Handle(int page, int size)
    {
        await using var db = CreateContext();
        _sql.Clear();

        var result = await new LatestQuotesQueryHandler(db)
            .HandleAsync(new LatestQuotesQuery(page, size), CancellationToken.None);

        db.ChangeTracker.Entries().Should().BeEmpty("the read side must not track entities");
        return result;
    }

    [Fact]
    public async Task HandleAsync_NoQuotes_ReturnsEmptyPageWithZeroTotals()
    {
        var result = await Handle(page: 1, size: 20);

        result.Should().BeEquivalentTo(new { Page = 1, Size = 20, TotalCount = 0, TotalPages = 0 });
        result.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task HandleAsync_QuotesInsertedOutOfOrder_ReturnsNewestFirst()
    {
        await AddQuote("middle", BaseTime.AddDays(1));
        await AddQuote("newest", BaseTime.AddDays(2));
        await AddQuote("oldest", BaseTime);

        var result = await Handle(page: 1, size: 20);

        result.Items.Select(i => i.Text).Should().Equal("newest", "middle", "oldest");
    }

    [Fact]
    public async Task HandleAsync_LegacyQuotesWithoutCreatedAt_AreListedAfterAllDatedQuotes()
    {
        await AddQuote("legacy 1", createdAt: null);
        await AddQuote("old", BaseTime.AddYears(-10));
        await AddQuote("legacy 2", createdAt: null);
        await AddQuote("new", BaseTime);

        var result = await Handle(page: 1, size: 20);

        result.Items.Select(i => i.Text).Take(2).Should().Equal("new", "old");
        result.Items.Skip(2).Should().OnlyContain(i => i.CreatedAt == null)
            .And.HaveCount(2);
    }

    [Fact]
    public async Task HandleAsync_SoftDeletedQuotes_AreExcludedFromItemsAndTotalCount()
    {
        var kept = await AddQuote("kept", BaseTime);
        await AddQuote("deleted newest", BaseTime.AddDays(5), deleted: true);
        await AddQuote("deleted legacy", createdAt: null, deleted: true);

        var result = await Handle(page: 1, size: 20);

        result.TotalCount.Should().Be(1);
        result.TotalPages.Should().Be(1);
        result.Items.Select(i => i.Id).Should().Equal(kept);
    }

    [Fact]
    public async Task HandleAsync_SecondPage_ReturnsNextSliceAndTotals()
    {
        for (var day = 0; day < 5; day++)
            await AddQuote($"day {day}", BaseTime.AddDays(day));

        var page1 = await Handle(page: 1, size: 2);
        var page2 = await Handle(page: 2, size: 2);
        var page3 = await Handle(page: 3, size: 2);

        page2.Should().BeEquivalentTo(new { Page = 2, Size = 2, TotalCount = 5, TotalPages = 3 });
        page1.Items.Select(i => i.Text).Should().Equal("day 4", "day 3");
        page2.Items.Select(i => i.Text).Should().Equal("day 2", "day 1");
        page3.Items.Select(i => i.Text).Should().Equal("day 0");
    }

    [Fact]
    public async Task HandleAsync_PageBeyondLastPage_ReturnsNoItemsButKeepsTotals()
    {
        await AddQuote("only", BaseTime);

        var result = await Handle(page: 3, size: 10);

        result.Should().BeEquivalentTo(new { Page = 3, Size = 10, TotalCount = 1, TotalPages = 1 });
        result.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task HandleAsync_HugePageNumber_DoesNotOverflow()
    {
        await AddQuote("only", BaseTime);

        var result = await Handle(page: int.MaxValue, size: 100);

        result.Items.Should().BeEmpty();
        result.TotalCount.Should().Be(1);
    }

    [Fact]
    public async Task HandleAsync_EqualTimestampsAcrossPages_EachQuoteAppearsExactlyOnce()
    {
        // Ties (same CreatedAt, and several nulls) are broken by Id, so pages never overlap.
        var ids = new List<Guid>();
        for (var i = 0; i < 4; i++)
            ids.Add(await AddQuote($"same time {i}", BaseTime));
        for (var i = 0; i < 3; i++)
            ids.Add(await AddQuote($"legacy {i}", createdAt: null));

        var seen = new List<Guid>();
        for (var page = 1; page <= 4; page++)
            seen.AddRange((await Handle(page, size: 2)).Items.Select(i => i.Id));

        seen.Should().OnlyHaveUniqueItems().And.BeEquivalentTo(ids);

        // The same request twice gives the same order.
        (await Handle(1, 7)).Items.Select(i => i.Id)
            .Should().Equal((await Handle(1, 7)).Items.Select(i => i.Id));
    }

    [Fact]
    public async Task HandleAsync_ProjectsOnlyFeedColumns_AndReturnsUtcTimes()
    {
        var id = await AddQuote("projected", BaseTime);

        var result = await Handle(page: 1, size: 20);

        result.Items.Should().Equal(new LatestQuoteItem(id, "Author", "projected", BaseTime));
        result.Items[0].CreatedAt!.Value.Kind.Should().Be(DateTimeKind.Utc);

        // The page query selects the four feed columns, never the whole entity.
        var pageSql = _sql.Single(s => s.Contains("ORDER BY"));
        pageSql.Should().NotContain("CreatedBy")
            .And.NotContain("\"Tag\"")
            .And.NotContain("\"Category\"");
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    public async Task HandleAsync_InvalidPaging_Throws(int page, int size)
    {
        await using var db = CreateContext();

        var act = () => new LatestQuotesQueryHandler(db)
            .HandleAsync(new LatestQuotesQuery(page, size), CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentException>();
    }
}

public class LatestQuotesQueryTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 100)]
    [InlineData(500, 20)]
    public void Validate_ValidPaging_ReturnsNoErrors(int page, int size) =>
        new LatestQuotesQuery(page, size).Validate().Should().BeEmpty();

    [Fact]
    public void Validate_InvalidPageAndSize_ReturnsBothMessages()
    {
        var errors = new LatestQuotesQuery(0, 101).Validate();

        errors["page"].Should().Equal("Page must be at least 1.");
        errors["size"].Should().Equal("Size must be between 1 and 100.");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Validate_SizeBelowOne_ReturnsSizeError(int size) =>
        new LatestQuotesQuery(1, size).Validate().Should().ContainKey("size")
            .And.NotContainKey("page");
}
