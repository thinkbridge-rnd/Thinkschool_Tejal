using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Piece2.Data;
using Piece2.Messaging;
using Piece2.Models;
using Quotes.Tests.Integration.Infrastructure;

namespace Quotes.Tests.Integration;

// The two QuoteCreated handlers and their deduplication. The derived classes run every test on
// both database providers, because each reports a duplicate key in its own way.
public abstract class QuoteCreatedHandlersTests
{
    // Only stops a broken test from hanging; no test waits this long when it passes.
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private static readonly FakeClock Clock =
        new(new DateTimeOffset(2026, 12, 29, 10, 0, 0, TimeSpan.Zero));

    // Points the options at this test's own, already migrated database.
    protected abstract void UseDatabase(DbContextOptionsBuilder options);

    protected QuotesDbContext CreateDb(params IInterceptor[] interceptors)
    {
        var options = new DbContextOptionsBuilder<QuotesDbContext>().AddInterceptors(interceptors);
        UseDatabase(options);
        return new QuotesDbContext((DbContextOptions<QuotesDbContext>)options.Options);
    }

    private static QuoteCreatedMessage CreateMessage(string messageId = "message-1") =>
        new(messageId, Guid.NewGuid(), "Ada Lovelace");

    // Each delivery gets its own DbContext, as it does in its own scope in the app.
    private async Task<bool> AuditAsync(
        QuoteCreatedMessage message, params IInterceptor[] interceptors)
    {
        await using var db = CreateDb(interceptors);
        return await new AuditQuoteCreatedHandler(new IdempotentMessageProcessor(db, Clock))
            .HandleAsync(message, CancellationToken.None);
    }

    private async Task<bool> NotifyAsync(QuoteCreatedMessage message)
    {
        await using var db = CreateDb();
        return await new NotificationQuoteCreatedHandler(new IdempotentMessageProcessor(db, Clock))
            .HandleAsync(message, CancellationToken.None);
    }

    private async Task AssertRowCountsAsync(int processed, int audits, int notifications)
    {
        await using var db = CreateDb();
        (await db.ProcessedMessages.CountAsync()).Should().Be(processed);
        (await db.QuoteAuditEntries.CountAsync()).Should().Be(audits);
        (await db.QuoteNotifications.CountAsync()).Should().Be(notifications);
    }

    [Fact]
    public async Task HandleAsync_SameMessageTwice_HasOneEffectPerSubscription()
    {
        // Arrange
        var message = CreateMessage();

        // Act
        var results = new[]
        {
            await AuditAsync(message), await AuditAsync(message),
            await NotifyAsync(message), await NotifyAsync(message)
        };

        // Assert: the second subscription is not blocked by the first one's record.
        results.Should().Equal(true, false, true, false);
        await AssertRowCountsAsync(processed: 2, audits: 1, notifications: 1);

        await using var db = CreateDb();
        (await db.ProcessedMessages.Select(p => p.Subscription).ToListAsync())
            .Should().BeEquivalentTo("audit", "notifications");
        var audit = await db.QuoteAuditEntries.SingleAsync();
        audit.QuoteId.Should().Be(message.QuoteId);
        audit.Author.Should().Be(message.Author);
        audit.CreatedAt.Should().Be(Clock.UtcNow.UtcDateTime);
        var notification = await db.QuoteNotifications.SingleAsync();
        notification.QuoteId.Should().Be(message.QuoteId);
        notification.Text.Should().Contain(message.Author);
    }

    [Fact]
    public async Task HandleAsync_DifferentMessageIds_AreProcessedIndependently()
    {
        // Act
        var first = await AuditAsync(CreateMessage("message-1"));
        var second = await AuditAsync(CreateMessage("message-2"));

        // Assert
        first.Should().BeTrue();
        second.Should().BeTrue();
        await AssertRowCountsAsync(processed: 2, audits: 2, notifications: 0);
    }

    [Fact]
    public async Task HandleAsync_SaveFails_LeavesNoRecord_AndTheMessageCanBeRetried()
    {
        // Arrange: Author is a required column, so the database rejects the audit entry.
        var message = CreateMessage();

        // Act
        var act = () => AuditAsync(message with { Author = null! });

        // Assert
        await act.Should().ThrowAsync<DbUpdateException>();
        await AssertRowCountsAsync(processed: 0, audits: 0, notifications: 0);

        (await AuditAsync(message)).Should().BeTrue();
        await AssertRowCountsAsync(processed: 1, audits: 1, notifications: 0);
    }

    [Fact]
    public async Task ProcessAsync_ChangesViolateAnotherUniqueKey_ThrowsInsteadOfReportingADuplicate()
    {
        // Arrange
        await AuditAsync(CreateMessage("message-1"));
        await using var db = CreateDb();
        var existingId = await db.QuoteAuditEntries.Select(entry => entry.Id).SingleAsync();

        // Act
        var act = () => new IdempotentMessageProcessor(db, Clock).ProcessAsync(
            AuditQuoteCreatedHandler.Subscription, "message-2",
            (context, now) =>
            {
                var entry = context.Add(new QuoteAuditEntry(Guid.NewGuid(), "Ada Lovelace", now));
                entry.Property(e => e.Id).CurrentValue = existingId;
            },
            CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<DbUpdateException>();
        await AssertRowCountsAsync(processed: 1, audits: 1, notifications: 0);
    }

    [Fact]
    public async Task HandleAsync_ConcurrentDuplicates_HaveOneEffect()
    {
        // Arrange: neither delivery may save until both have passed the "already processed" check.
        var message = CreateMessage();
        var bothChecked = new SaveBarrier(participants: 2);

        // Act
        var results = await Task.WhenAll(
                Task.Run(() => AuditAsync(message, bothChecked)),
                Task.Run(() => AuditAsync(message, bothChecked)))
            .WaitAsync(Timeout);

        // Assert
        results.Should().BeEquivalentTo([true, false]);
        await AssertRowCountsAsync(processed: 1, audits: 1, notifications: 0);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public async Task HandleAsync_MissingMessageId_Throws(string? messageId)
    {
        // Act
        var act = () => AuditAsync(CreateMessage(messageId!));

        // Assert
        await act.Should().ThrowAsync<ArgumentException>();
        await AssertRowCountsAsync(processed: 0, audits: 0, notifications: 0);
    }

    // Holds every save until the given number of contexts are about to save.
    private sealed class SaveBarrier(int participants) : SaveChangesInterceptor
    {
        private readonly TaskCompletionSource _allArrived =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _arrived;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _arrived) == participants)
                _allArrived.SetResult();

            await _allArrived.Task.WaitAsync(Timeout, cancellationToken);
            return result;
        }
    }
}

// A temporary SQLite file per test; needs no Docker.
public sealed class SqliteQuoteCreatedHandlersTests : QuoteCreatedHandlersTests, IAsyncLifetime
{
    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"piece2-messages-{Guid.NewGuid():N}.db");

    protected override void UseDatabase(DbContextOptionsBuilder options) =>
        options.UseSqlite($"Data Source={_dbPath}");

    public async Task InitializeAsync()
    {
        await using var db = CreateDb();
        await db.Database.MigrateAsync();
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
        return Task.CompletedTask;
    }
}

// A database per test in the shared SQL Server container.
[Collection(SqlServerCollection.Name)]
public sealed class SqlServerQuoteCreatedHandlersTests(SqlServerContainerFixture sqlServer)
    : QuoteCreatedHandlersTests, IAsyncLifetime
{
    // Used for its database name and cleanup; the app itself is never started.
    private readonly QuotesApiFactory _factory = new(sqlServer);

    protected override void UseDatabase(DbContextOptionsBuilder options) =>
        options.UseQuotesSqlServer(_factory.ConnectionString);

    public async Task InitializeAsync()
    {
        await using var db = CreateDb();
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();
}
