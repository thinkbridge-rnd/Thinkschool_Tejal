using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Piece2.Data;
using Piece2.Messaging;
using Piece2.Models;
using Piece2.Outbox;
using Piece2.Repositories;

namespace Quotes.Tests.Unit.Repositories;

// Saves to a real (in-memory) SQLite database, because the all-or-nothing guarantee comes from
// the database transaction.
public sealed class QuoteRepositoriesTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 14, 4, 0, 15, DateTimeKind.Utc);

    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly Quote _quote =
        ((QuoteCreationResult.Success)Quote.Create("Ada Lovelace", "Text", "internal:user-1", Now)).Value;
    private readonly OutboxMessage _outboxMessage;

    public QuoteRepositoriesTests()
    {
        _outboxMessage = OutboxMessage.ForQuoteCreated(
            QuoteCreatedMessage.Create(_quote.Id, _quote.Author), Now);

        _connection.Open();

        using var db = CreateContext();
        db.Database.EnsureCreated();
    }

    public void Dispose() => _connection.Dispose();

    private QuotesDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<QuotesDbContext>().UseSqlite(_connection).Options);

    [Fact]
    public async Task AddAsync_SavesTheQuoteAndItsOutboxMessageWithOneSave()
    {
        // Arrange
        var saves = 0;

        await using (var db = CreateContext())
        {
            db.SavingChanges += (_, _) => saves++;

            // Act
            await new QuoteRepositories(db, NullLogger<QuoteRepositories>.Instance)
                .AddAsync(_quote, _outboxMessage, CancellationToken.None);
        }

        // Assert
        saves.Should().Be(1);
        await using var check = CreateContext();
        (await check.Quotes.SingleAsync()).Should().BeEquivalentTo(_quote);
        (await check.OutboxMessages.SingleAsync()).Should().BeEquivalentTo(_outboxMessage);
    }

    // Failing each insert in turn covers both orders: whichever row is written first must be
    // rolled back when the other one fails.
    [Theory]
    [InlineData("Quotes")]
    [InlineData("OutboxMessages")]
    public async Task AddAsync_OneInsertFails_SavesNeither(string failingTable)
    {
        // Arrange
        await using (var db = CreateContext())
        {
            var sql = $"""
                CREATE TRIGGER FailInsert BEFORE INSERT ON {failingTable}
                BEGIN SELECT RAISE(ABORT, 'Test insert failure'); END
                """;
            await db.Database.ExecuteSqlRawAsync(sql);

            // Act
            var act = () => new QuoteRepositories(db, NullLogger<QuoteRepositories>.Instance)
                .AddAsync(_quote, _outboxMessage, CancellationToken.None);

            // Assert
            (await act.Should().ThrowAsync<DbUpdateException>())
                .WithInnerException<SqliteException>().WithMessage("*Test insert failure*");
        }

        await using var check = CreateContext();
        (await check.Quotes.CountAsync()).Should().Be(0);
        (await check.OutboxMessages.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task GetByIdsAsync_ActiveAndSoftDeletedIds_ReturnsOnlyTheRequestedActiveQuotes()
    {
        // Arrange
        var firstActive = CreateQuote("First active");
        var secondActive = CreateQuote("Second active");
        var deleted = CreateQuote("Deleted");
        deleted.SoftDelete();
        var notRequested = CreateQuote("Not requested");

        await using (var arrange = CreateContext())
        {
            arrange.Quotes.AddRange(firstActive, secondActive, deleted, notRequested);
            await arrange.SaveChangesAsync();
        }

        await using var db = CreateContext();

        // Act
        var result = await new QuoteRepositories(db, NullLogger<QuoteRepositories>.Instance)
            .GetByIdsAsync([firstActive.Id, deleted.Id, secondActive.Id], CancellationToken.None);

        // Assert: in any order, because the query does not sort.
        result.Should().NotBeNull();
        result!.Select(quote => quote.Id).Should().BeEquivalentTo([firstActive.Id, secondActive.Id]);
        result.Should().OnlyContain(quote => !quote.IsDeleted);
    }

    private static Quote CreateQuote(string text) =>
        ((QuoteCreationResult.Success)Quote.Create("Ada Lovelace", text, "internal:user-1", Now)).Value;
}
