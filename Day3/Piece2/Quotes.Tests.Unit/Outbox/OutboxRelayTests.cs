using System.Collections.Concurrent;
using Azure.Messaging.ServiceBus;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Piece2.Data;
using Piece2.Extensions;
using Piece2.Messaging;
using Piece2.Outbox;
using Piece2.Services;

namespace Quotes.Tests.Unit.Outbox;

// The relay with the services AddInfrastructure registers, including the real publisher, and a
// SQLite file. Only the clock and the Service Bus client are fake.
public sealed class OutboxRelayTests : IAsyncLifetime
{
    // Only stops a broken test from hanging; no test waits this long when it passes.
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    // Long enough that a test sees only the first check, which runs at startup.
    private const int OneCheckOnly = 3600;

    private static readonly DateTime CreatedAt = new(2026, 12, 30, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Now = new(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc);

    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"piece2-relay-{Guid.NewGuid():N}.db");

    private readonly ConcurrentQueue<ServiceBusMessage> _sent = new();
    private readonly ConcurrentQueue<LogLevel> _logs = new();
    private Func<ServiceBusMessage, CancellationToken, Task> _send = (_, _) => Task.CompletedTask;
    private ServiceProvider _services = null!;
    private OutboxRelay _relay = null!;

    public async Task InitializeAsync()
    {
        CreateRelay(OneCheckOnly);
        await WithDb(db => db.Database.MigrateAsync());
    }

    public async Task DisposeAsync()
    {
        await _relay.StopAsync(CancellationToken.None);
        _relay.Dispose();
        await _services.DisposeAsync();
        SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
    }

    [Fact]
    public async Task PendingMessage_IsSentWithItsOwnMessageIdAndPayload_ThenMarkedSent()
    {
        // Arrange
        var quoteId = Guid.NewGuid();
        var pending = await AddAsync(quoteId);

        // Act
        await _relay.StartAsync(CancellationToken.None);
        await WaitUntilSentAsync(pending);

        // Assert
        var sent = _sent.Should().ContainSingle().Subject;
        sent.MessageId.Should().Be($"quote-created:{quoteId}");
        sent.Body.ToString().Should().Be(pending.Payload);
        (await SentAtAsync(pending)).Should().Be(Now);
    }

    [Fact]
    public async Task SentAt_IsStillNullWhileTheMessageIsBeingSent()
    {
        // Arrange
        var pending = await AddAsync();
        var sending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _send = (_, _) =>
        {
            sending.SetResult();
            return finish.Task;
        };

        // Act
        await _relay.StartAsync(CancellationToken.None);
        await sending.Task.WaitAsync(Timeout);
        var sentAtWhileSending = await SentAtAsync(pending);
        finish.SetResult();
        await WaitUntilSentAsync(pending);

        // Assert
        sentAtWhileSending.Should().BeNull();
    }

    [Fact]
    public async Task SeveralBatches_AreAllSentInOneCheck_OldestFirst_AndSentOnesAreSkipped()
    {
        // Arrange: inserted out of order, with more messages than fit in two batches of two.
        CreateRelay(OneCheckOnly, batchSize: 2);
        var third = await AddAsync(minute: 3);
        var first = await AddAsync(minute: 1);
        var fifth = await AddAsync(minute: 5);
        var second = await AddAsync(minute: 2);
        var fourth = await AddAsync(minute: 4);
        await AddAsync(minute: 0, sentAt: CreatedAt);

        // Act
        await _relay.StartAsync(CancellationToken.None);
        await WaitUntilSentAsync(first, second, third, fourth, fifth);

        // Assert
        _sent.Select(message => message.Body.ToString()).Should().Equal(
            new[] { first, second, third, fourth, fifth }.Select(message => message.Payload));
    }

    [Fact]
    public async Task SendFails_LeavesThatMessagePending_AndStillSendsNewerOnes()
    {
        // Arrange: a batch of one, so the failed message fills its whole batch.
        CreateRelay(OneCheckOnly, batchSize: 1);
        var failing = await AddAsync(minute: 1);
        var next = await AddAsync(minute: 2);
        _send = (message, _) => message.Body.ToString() == failing.Payload
            ? throw new ServiceBusException("Test failure", ServiceBusFailureReason.ServiceTimeout)
            : Task.CompletedTask;

        // Act
        await _relay.StartAsync(CancellationToken.None);
        await WaitUntilSentAsync(next);

        // Assert
        (await SentAtAsync(failing)).Should().BeNull();
        _logs.Should().ContainSingle(level => level == LogLevel.Error);
    }

    [Fact]
    public async Task SendFailsOnce_IsRetriedByALaterCheck_WithTheSameMessageId()
    {
        // Arrange. The exception is a cancellation that is not a shutdown, such as a timeout.
        CreateRelay(pollingIntervalSeconds: 1);
        var pending = await AddAsync();
        var attempts = 0;
        _send = (_, _) => ++attempts == 1 ? throw new TaskCanceledException() : Task.CompletedTask;

        // Act
        await _relay.StartAsync(CancellationToken.None);
        await WaitUntilSentAsync(pending);

        // Assert
        _sent.Should().HaveCount(2);
        _sent.Select(message => message.MessageId).Distinct().Should().ContainSingle();
    }

    [Theory]
    [InlineData("QuoteCreated", "not json")]
    [InlineData("QuoteCreated", "null")]
    [InlineData("QuoteCreated", """{"messageId":"quote-created:1","author":"camelCase"}""")]
    [InlineData("SomethingElse", """{"MessageId":"1","QuoteId":"11111111-2222-3333-4444-555555555555","Author":"A"}""")]
    public async Task UnreadableMessage_IsNotSent_AndDoesNotBlockTheNextOne(string type, string payload)
    {
        // Arrange
        CreateRelay(OneCheckOnly, batchSize: 1);
        var unreadable = await AddAsync(minute: 1, type: type, payload: payload);
        var next = await AddAsync(minute: 2);

        // Act
        await _relay.StartAsync(CancellationToken.None);
        await WaitUntilSentAsync(next);

        // Assert
        _sent.Should().ContainSingle();
        (await SentAtAsync(unreadable)).Should().BeNull();
    }

    [Fact]
    public async Task DatabaseFails_RelayKeepsRunningAndRecovers()
    {
        // Arrange
        CreateRelay(pollingIntervalSeconds: 1);
        var pending = await AddAsync();
        await WithDb(db => db.Database.ExecuteSqlRawAsync("ALTER TABLE OutboxMessages RENAME TO Hidden"));

        // Act
        await _relay.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => Task.FromResult(_logs.Contains(LogLevel.Error)));
        await WithDb(db => db.Database.ExecuteSqlRawAsync("ALTER TABLE Hidden RENAME TO OutboxMessages"));

        // Assert
        await WaitUntilSentAsync(pending);
    }

    [Fact]
    public async Task StopWhileSending_CancelsTheSend_AndLeavesTheMessagePending()
    {
        // Arrange
        var pending = await AddAsync();
        var sending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _send = (_, ct) =>
        {
            sending.SetResult();
            return Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, ct);
        };
        await _relay.StartAsync(CancellationToken.None);
        await sending.Task.WaitAsync(Timeout);

        // Act
        await _relay.StopAsync(CancellationToken.None).WaitAsync(Timeout);

        // Assert
        _relay.ExecuteTask!.IsCompletedSuccessfully.Should().BeTrue("shutdown is not a failure");
        (await SentAtAsync(pending)).Should().BeNull();
        _logs.Should().NotContain(LogLevel.Error);
    }

    [Fact]
    public async Task StopJustAfterSending_StillMarksTheMessageSent()
    {
        // Arrange: the send succeeds although the app started stopping in the meantime.
        var pending = await AddAsync();
        var sending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _send = (_, _) =>
        {
            sending.SetResult();
            return finish.Task;
        };
        await _relay.StartAsync(CancellationToken.None);
        await sending.Task.WaitAsync(Timeout);

        // Act
        var stopping = _relay.StopAsync(CancellationToken.None);
        finish.SetResult();
        await stopping.WaitAsync(Timeout);

        // Assert
        (await SentAtAsync(pending)).Should().Be(Now);
    }

    [Fact]
    public async Task StopWhileWaitingForTheNextCheck_EndsPromptly()
    {
        // Arrange
        var pending = await AddAsync();
        await _relay.StartAsync(CancellationToken.None);
        await WaitUntilSentAsync(pending);

        // Act
        await _relay.StopAsync(CancellationToken.None).WaitAsync(Timeout);

        // Assert
        _relay.ExecuteTask!.IsCompletedSuccessfully.Should().BeTrue();
    }

    // ---------- helpers ----------

    private void CreateRelay(int pollingIntervalSeconds, int batchSize = 20)
    {
        var sender = Substitute.For<ServiceBusSender>();
        sender.SendMessageAsync(Arg.Any<ServiceBusMessage>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _sent.Enqueue(call.Arg<ServiceBusMessage>());
                return _send(call.Arg<ServiceBusMessage>(), call.Arg<CancellationToken>());
            });

        var client = Substitute.For<ServiceBusClient>();
        client.CreateSender("quote-events").Returns(sender);

        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(new DateTimeOffset(Now));

        _services = new ServiceCollection()
            .AddLogging(logging => logging.AddProvider(new LogRecorder(_logs)))
            .AddInfrastructure(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Quotes"] = $"Data Source={_dbPath}",
                    ["ServiceBus:FullyQualifiedNamespace"] = "unused.servicebus.windows.net",
                    ["ServiceBus:TopicName"] = "quote-events",
                    ["OutboxRelay:PollingIntervalSeconds"] = pollingIntervalSeconds.ToString(),
                    ["OutboxRelay:BatchSize"] = batchSize.ToString()
                })
                .Build())
            .Replace(ServiceDescriptor.Singleton(client))
            .Replace(ServiceDescriptor.Singleton(clock))
            .BuildServiceProvider(validateScopes: true);

        _relay = ActivatorUtilities.CreateInstance<OutboxRelay>(_services);
    }

    private async Task<OutboxMessage> AddAsync(
        Guid? quoteId = null,
        int minute = 0,
        DateTime? sentAt = null,
        string? type = null,
        string? payload = null)
    {
        var message = OutboxMessage.ForQuoteCreated(
            QuoteCreatedMessage.Create(quoteId ?? Guid.NewGuid(), "Ada Lovelace"),
            CreatedAt.AddMinutes(minute));
        message.SentAt = sentAt;
        message.Type = type ?? message.Type;
        message.Payload = payload ?? message.Payload;

        await WithDb(db =>
        {
            db.OutboxMessages.Add(message);
            return db.SaveChangesAsync();
        });

        return message;
    }

    private async Task<DateTime?> SentAtAsync(OutboxMessage message)
    {
        DateTime? sentAt = null;
        await WithDb(async db =>
            sentAt = (await db.OutboxMessages.SingleAsync(row => row.Id == message.Id)).SentAt);
        return sentAt;
    }

    private Task WaitUntilSentAsync(params OutboxMessage[] messages) =>
        WaitUntilAsync(async () =>
        {
            foreach (var message in messages)
                if (await SentAtAsync(message) is null)
                    return false;

            return true;
        });

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        using var timeout = new CancellationTokenSource(Timeout);

        while (!await condition())
            await Task.Delay(20, timeout.Token);
    }

    private async Task WithDb(Func<QuotesDbContext, Task> action)
    {
        await using var scope = _services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<QuotesDbContext>());
    }

    // Keeps the levels of what the relay itself logs.
    private sealed class LogRecorder(ConcurrentQueue<LogLevel> levels) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) =>
            new Logger(categoryName == typeof(OutboxRelay).FullName ? levels : null);

        public void Dispose()
        {
        }

        private sealed class Logger(ConcurrentQueue<LogLevel>? levels) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter) =>
                levels?.Enqueue(logLevel);
        }
    }
}
