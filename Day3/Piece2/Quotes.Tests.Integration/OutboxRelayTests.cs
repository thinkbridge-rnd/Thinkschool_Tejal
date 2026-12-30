using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Piece2.Data;
using Piece2.Messaging;
using Piece2.Outbox;
using Piece2.Services;
using Quotes.Tests.Integration.Infrastructure;

namespace Quotes.Tests.Integration;

// The relay's queries on SQL Server. Quotes.Tests.Unit covers its behaviour in detail on SQLite.
[Collection(SqlServerCollection.Name)]
public sealed class OutboxRelayTests(SqlServerContainerFixture sqlServer) : IAsyncLifetime
{
    // Only stops a broken test from hanging; no test waits this long when it passes.
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private static readonly DateTime CreatedAt = new(2026, 12, 30, 9, 0, 0, DateTimeKind.Utc);

    // Used for its database name and cleanup; the app itself is never started.
    private readonly QuotesApiFactory _factory = new(sqlServer);

    public async Task InitializeAsync()
    {
        await using var db = CreateDb();
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task PendingMessages_ArePublishedOldestFirst_AndOnlyTheFailedOneStaysPending()
    {
        // Arrange: batches of two, so the second one skips the failed message.
        var messages = Enumerable.Range(1, 4)
            .Select(minute => (
                Event: QuoteCreatedMessage.Create(Guid.NewGuid(), $"Author {minute}"),
                CreatedAt: CreatedAt.AddMinutes(minute)))
            .ToList();
        await using (var db = CreateDb())
        {
            db.OutboxMessages.AddRange(messages.AsEnumerable().Reverse()
                .Select(message => OutboxMessage.ForQuoteCreated(message.Event, message.CreatedAt)));
            await db.SaveChangesAsync();
        }

        var publisher = new FakePublisher(failFor: messages[0].Event.MessageId);
        await using var services = new ServiceCollection()
            .AddDbContext<QuotesDbContext>(options => options.UseQuotesSqlServer(_factory.ConnectionString))
            .BuildServiceProvider(validateScopes: true);
        using var relay = new OutboxRelay(
            services.GetRequiredService<IServiceScopeFactory>(),
            publisher,
            new SystemClock(),
            Options.Create(new OutboxRelayOptions { PollingIntervalSeconds = 3600, BatchSize = 2 }),
            NullLogger<OutboxRelay>.Instance);

        // Act: stopping waits until the last message is marked as sent.
        await relay.StartAsync(CancellationToken.None);
        await publisher.WaitForAttemptsAsync(messages.Count).WaitAsync(Timeout);
        await relay.StopAsync(CancellationToken.None).WaitAsync(Timeout);

        // Assert
        publisher.Attempts.Should().Equal(messages.Select(message => message.Event));
        await using var check = CreateDb();
        var rows = await check.OutboxMessages.OrderBy(row => row.CreatedAt).ToListAsync();
        rows[0].SentAt.Should().BeNull();
        rows.Skip(1).Should().HaveCount(3).And.OnlyContain(row => row.SentAt != null);
    }

    private QuotesDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<QuotesDbContext>();
        options.UseQuotesSqlServer(_factory.ConnectionString);
        return new QuotesDbContext(options.Options);
    }

    private sealed class FakePublisher(string failFor) : IQuoteEventPublisher
    {
        private readonly SemaphoreSlim _attempted = new(0);

        public List<QuoteCreatedMessage> Attempts { get; } = [];

        public Task PublishAsync(QuoteCreatedMessage message, CancellationToken ct)
        {
            Attempts.Add(message);
            _attempted.Release();

            return message.MessageId == failFor
                ? Task.FromException(new InvalidOperationException("Test publish failure"))
                : Task.CompletedTask;
        }

        public async Task WaitForAttemptsAsync(int count)
        {
            for (var i = 0; i < count; i++)
                await _attempted.WaitAsync();
        }
    }
}
