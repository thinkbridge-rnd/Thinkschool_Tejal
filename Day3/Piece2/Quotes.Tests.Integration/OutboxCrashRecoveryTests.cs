using System.Collections.Concurrent;
using System.Data.Common;
using Azure.Messaging.ServiceBus;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Piece2.Data;
using Piece2.Extensions;
using Piece2.Messaging;
using Piece2.Models;
using Piece2.Outbox;
using Piece2.Repositories;
using Piece2.Services;
using Quotes.Tests.Integration.Infrastructure;
using Xunit.Abstractions;

namespace Quotes.Tests.Integration;

// What happens to an event when the relay is interrupted and the app starts again on the same
// database. The derived classes run both tests on SQLite and on SQL Server.
//
// An "app" here is a service provider built by AddInfrastructure, so the relay, publisher, consumer,
// handlers and duplicate detection are the real ones. Only the Service Bus client and the clock are
// fake. The interruption is simulated inside the test process: no process is killed, and no real
// broker is involved.
public abstract class OutboxCrashRecoveryTests(ITestOutputHelper output)
{
    // Only stops a broken test from hanging; no test waits this long when it passes.
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private static readonly DateTimeOffset FirstStart = new(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset SecondStart = FirstStart.AddMinutes(10);

    // The app's own settings for this test's already migrated database.
    protected abstract string Provider { get; }
    protected abstract string ConnectionString { get; }

    [Fact]
    public async Task RelayStopsBeforePublishing_AfterRestart_PublishesThePendingMessage()
    {
        // Arrange: a committed quote, and a broker that does not answer.
        var broker = new FakeBroker { HoldSends = true };
        Quote quote;

        await using (var firstApp = CreateApp("app 1", broker, FirstStart, new OutboxUpdateInterceptor()))
        {
            quote = await SaveQuoteAsync(firstApp);
            await AssertStateAsync("after commit", broker, accepted: 0, sentAt: null);

            // Act: stop the relay while it waits for the broker to accept the message.
            await firstApp.Relay.StartAsync(CancellationToken.None);
            await broker.SendStarted.WaitAsync(Timeout);
            await firstApp.Relay.StopAsync(CancellationToken.None).WaitAsync(Timeout);
        }

        // Assert
        broker.SendAttempts.Should().Be(1, "the relay must have been interrupted during a send");
        await AssertStateAsync("after interruption", broker, accepted: 0, sentAt: null);

        // Act: a new app on the same database, with the broker available again.
        broker.HoldSends = false;
        var update = new OutboxUpdateInterceptor();

        await using (var secondApp = CreateApp("app 2", broker, SecondStart, update))
        {
            await secondApp.Relay.StartAsync(CancellationToken.None);
            await update.Saved.WaitAsync(Timeout);
            await secondApp.Relay.StopAsync(CancellationToken.None).WaitAsync(Timeout);
        }

        // Assert
        await AssertStateAsync("after restart", broker, accepted: 1, sentAt: SecondStart);
        await AssertIsTheSavedEventAsync(broker.Accepted.Single(), quote);
    }

    [Fact]
    public async Task RelayStopsAfterPublishing_BeforeSavingSentAt_RepublishesAndTheConsumerProcessesItOnce()
    {
        // Arrange: the first app never gets to save SentAt.
        var broker = new FakeBroker();
        var interruption = new OutboxUpdateInterceptor { Interrupt = true };
        Quote quote;

        await using (var firstApp = CreateApp("app 1", broker, FirstStart, interruption))
        {
            quote = await SaveQuoteAsync(firstApp);
            await AssertStateAsync("after commit", broker, accepted: 0, sentAt: null);
            await AssertConsumerEffectsAsync(processed: 0, audits: 0, notifications: 0);

            // Act: the message is accepted, and the relay is held just before it updates the row.
            await firstApp.Relay.StartAsync(CancellationToken.None);
            await interruption.Reached.WaitAsync(Timeout);

            // The broker delivers the accepted message to both subscriptions straight away.
            await firstApp.DeliverToBothSubscriptionsAsync(broker.Accepted.Single());

            // Stopping starts before the update fails, so the relay cannot begin another check.
            var stopping = firstApp.Relay.StopAsync(CancellationToken.None);
            interruption.FailUpdate();
            await stopping.WaitAsync(Timeout);

            firstApp.Logs.Should().ContainSingle(log => log.StartsWith("Published outbox message"));
            firstApp.Logs.Where(log => log.StartsWith("Completed message")).Should().HaveCount(2)
                .And.OnlyContain(log => log.EndsWith("(duplicate: False)"));
        }

        // Assert
        interruption.UpdatesIntercepted.Should().Be(1, "otherwise nothing was interrupted");
        interruption.UpdatesExecuted.Should().Be(0);
        await AssertStateAsync("after interruption", broker, accepted: 1, sentAt: null);
        await AssertConsumerEffectsAsync(processed: 2, audits: 1, notifications: 1);

        // Act: a new app on the same database.
        var update = new OutboxUpdateInterceptor();

        await using (var secondApp = CreateApp("app 2", broker, SecondStart, update))
        {
            await secondApp.Relay.StartAsync(CancellationToken.None);
            await update.Saved.WaitAsync(Timeout);
            await secondApp.Relay.StopAsync(CancellationToken.None).WaitAsync(Timeout);

            // Assert: the same event was sent again.
            await AssertStateAsync("after restart", broker, accepted: 2, sentAt: SecondStart);
            foreach (var message in broker.Accepted)
                await AssertIsTheSavedEventAsync(message, quote);

            // Act: the second copy reaches the consumer of the new app.
            await secondApp.DeliverToBothSubscriptionsAsync(broker.Accepted.Last());

            // Assert: both subscriptions completed it as a duplicate.
            secondApp.CompletedDeliveries.Should().Be(2);
            secondApp.Logs.Where(log => log.StartsWith("Completed message")).Should().HaveCount(2)
                .And.OnlyContain(log => log.EndsWith("(duplicate: True)"));
        }

        await AssertConsumerEffectsAsync(processed: 2, audits: 1, notifications: 1);
        await using var db = CreateDb();
        (await db.ProcessedMessages.Select(message => message.Subscription).ToListAsync())
            .Should().BeEquivalentTo("audit", "notifications");
        (await db.ProcessedMessages.Select(message => message.MessageId).Distinct().ToListAsync())
            .Should().Equal($"quote-created:{quote.Id}");
        (await db.QuoteAuditEntries.SingleAsync()).QuoteId.Should().Be(quote.Id);
        (await db.QuoteNotifications.SingleAsync()).QuoteId.Should().Be(quote.Id);
    }

    // ---------- helpers ----------

    protected QuotesDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<QuotesDbContext>();

        if (Provider == "SqlServer")
            options.UseQuotesSqlServer(ConnectionString);
        else
            options.UseSqlite(ConnectionString);

        return new QuotesDbContext(options.Options);
    }

    private App CreateApp(
        string name, FakeBroker broker, DateTimeOffset now, OutboxUpdateInterceptor interceptor)
    {
        output.WriteLine($"--- {name} created on {Provider}");
        return new App(name, Provider, ConnectionString, broker, new FakeClock(now), interceptor, output);
    }

    // Saves the quote and its event through the app's own repository.
    private static async Task<Quote> SaveQuoteAsync(App app)
    {
        var createdAt = FirstStart.UtcDateTime;
        var quote = ((QuoteCreationResult.Success)
            Quote.Create("Ada Lovelace", "Text", "internal:user-1", createdAt)).Value;

        await using var scope = app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IQuoteRepositories>().AddAsync(
            quote,
            OutboxMessage.ForQuoteCreated(QuoteCreatedMessage.Create(quote.Id, quote.Author), createdAt),
            CancellationToken.None);

        return quote;
    }

    // Reads the database through a new context, outside any app.
    private async Task AssertStateAsync(
        string moment, FakeBroker broker, int accepted, DateTimeOffset? sentAt)
    {
        await using var db = CreateDb();
        var quotes = await db.Quotes.CountAsync();
        var row = (await db.OutboxMessages.ToListAsync()).Should().ContainSingle().Subject;

        output.WriteLine(
            $"[{moment}] Quotes: {quotes}, OutboxMessages: 1, " +
            $"SentAt: {row.SentAt?.ToString("yyyy-MM-dd HH:mm:ss") ?? "NULL"}, " +
            $"accepted sends: {broker.Accepted.Count}");

        quotes.Should().Be(1);
        row.SentAt.Should().Be(sentAt?.UtcDateTime);
        broker.Accepted.Should().HaveCount(accepted);
    }

    private async Task AssertConsumerEffectsAsync(int processed, int audits, int notifications)
    {
        await using var db = CreateDb();
        var actual = (
            Processed: await db.ProcessedMessages.CountAsync(),
            Audits: await db.QuoteAuditEntries.CountAsync(),
            Notifications: await db.QuoteNotifications.CountAsync());

        output.WriteLine(
            $"    ProcessedMessages: {actual.Processed}, QuoteAuditEntries: {actual.Audits}, " +
            $"QuoteNotifications: {actual.Notifications}");

        actual.Should().Be((processed, audits, notifications));
    }

    private async Task AssertIsTheSavedEventAsync(ServiceBusMessage message, Quote quote)
    {
        output.WriteLine($"    accepted: MessageId {message.MessageId}, body {message.Body}");

        await using var db = CreateDb();
        message.MessageId.Should().Be($"quote-created:{quote.Id}");
        message.Body.ToString().Should().Be((await db.OutboxMessages.SingleAsync()).Payload);
        message.Body.ToObjectFromJson<QuoteCreatedMessage>().Should().Be(
            new QuoteCreatedMessage($"quote-created:{quote.Id}", quote.Id, "Ada Lovelace"));
    }

    // One run of the application, without its web server. Only the relay is started.
    private sealed class App : IAsyncDisposable
    {
        private readonly FakeServiceBusClient _client;
        private readonly FakeReceiver _receiver = new();
        private readonly LogRecorder _logs;

        public App(
            string name,
            string provider,
            string connectionString,
            FakeBroker broker,
            IClock clock,
            OutboxUpdateInterceptor interceptor,
            ITestOutputHelper output)
        {
            _client = new FakeServiceBusClient(broker);
            _logs = new LogRecorder(name, output);

            Services = new ServiceCollection()
                .AddLogging(logging => logging.AddProvider(_logs))
                .AddInfrastructure(new ConfigurationBuilder()
                    .AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        [InfrastructureExtensions.ProviderKey] = provider,
                        ["ConnectionStrings:Quotes"] = connectionString,
                        ["ServiceBus:FullyQualifiedNamespace"] = "unused.servicebus.windows.net",
                        ["ServiceBus:TopicName"] = "quote-events",
                        // Long enough that a relay only makes the check that runs at startup.
                        ["OutboxRelay:PollingIntervalSeconds"] = "3600"
                    })
                    .Build())
                .ConfigureDbContext<QuotesDbContext>(options => options.AddInterceptors(interceptor))
                .Replace(ServiceDescriptor.Singleton<ServiceBusClient>(_client))
                .Replace(ServiceDescriptor.Singleton(clock))
                .BuildServiceProvider(validateScopes: true);

            // This also creates the consumer, which registers its callbacks on the fake processors.
            var hostedServices = Services.GetServices<IHostedService>().ToList();
            Relay = hostedServices.OfType<OutboxRelay>().Single();
            hostedServices.OfType<QuoteEventConsumer>().Should().ContainSingle();
        }

        public ServiceProvider Services { get; }

        public OutboxRelay Relay { get; }

        public IReadOnlyCollection<string> Logs => _logs.Messages;

        public int CompletedDeliveries => _receiver.Completed;

        // As the topic does: each subscription gets its own copy, with the same id and body.
        public async Task DeliverToBothSubscriptionsAsync(ServiceBusMessage sent)
        {
            _client.Processors.Keys.Should().BeEquivalentTo("audit", "notifications");

            foreach (var processor in _client.Processors.Values)
                await processor.DeliverAsync(new ProcessMessageEventArgs(
                    ServiceBusModelFactory.ServiceBusReceivedMessage(
                        sent.Body, messageId: sent.MessageId, contentType: sent.ContentType, deliveryCount: 1),
                    _receiver,
                    CancellationToken.None));
        }

        public async ValueTask DisposeAsync()
        {
            await Relay.StopAsync(CancellationToken.None);
            await Services.DisposeAsync();
        }
    }

    // Watches the relay's UPDATE of OutboxMessages. With Interrupt, the command is held and then fails
    // before it is sent to the database.
    private sealed class OutboxUpdateInterceptor : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _reached = NewSignal();
        private readonly TaskCompletionSource _fail = NewSignal();
        private readonly TaskCompletionSource _saved = NewSignal();
        private int _intercepted;
        private int _executed;

        public bool Interrupt { get; init; }

        public Task Reached => _reached.Task;
        public Task Saved => _saved.Task;
        public int UpdatesIntercepted => _intercepted;
        public int UpdatesExecuted => _executed;

        public void FailUpdate() => _fail.SetResult();

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (!Interrupt || !IsOutboxUpdate(command, eventData))
                return result;

            Interlocked.Increment(ref _intercepted);
            _reached.TrySetResult();
            await _fail.Task.WaitAsync(Timeout, CancellationToken.None);

            throw new InvalidOperationException("Simulated interruption before SentAt is saved");
        }

        public override ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default)
        {
            if (IsOutboxUpdate(command, eventData))
            {
                Interlocked.Increment(ref _executed);
                _saved.TrySetResult();
            }

            return ValueTask.FromResult(result);
        }

        // ExecuteUpdate is how the relay saves SentAt. The SQL itself differs between providers.
        private static bool IsOutboxUpdate(DbCommand command, CommandEventData eventData) =>
            eventData.CommandSource == CommandSource.ExecuteUpdate &&
            command.CommandText.Contains("OutboxMessages", StringComparison.Ordinal);
    }

    // The broker outlives the apps, as the real one does.
    private sealed class FakeBroker
    {
        private readonly TaskCompletionSource _sendStarted = NewSignal();
        private int _sendAttempts;

        // True: a send waits, without being accepted, until it is cancelled.
        public bool HoldSends { get; set; }

        public ConcurrentQueue<ServiceBusMessage> Accepted { get; } = new();
        public Task SendStarted => _sendStarted.Task;
        public int SendAttempts => _sendAttempts;

        public async Task SendAsync(ServiceBusMessage message, CancellationToken ct)
        {
            Interlocked.Increment(ref _sendAttempts);
            _sendStarted.TrySetResult();

            if (HoldSends)
                await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, ct);

            Accepted.Enqueue(message);
        }
    }

    private sealed class FakeServiceBusClient(FakeBroker broker) : ServiceBusClient
    {
        public Dictionary<string, FakeProcessor> Processors { get; } = [];

        public override ServiceBusSender CreateSender(string queueOrTopicName) => new FakeSender(broker);

        public override ServiceBusProcessor CreateProcessor(
            string topicName, string subscriptionName, ServiceBusProcessorOptions options) =>
            Processors[subscriptionName] = new FakeProcessor();

        public override ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeSender(FakeBroker broker) : ServiceBusSender
    {
        public override Task SendMessageAsync(
            ServiceBusMessage message, CancellationToken cancellationToken = default) =>
            broker.SendAsync(message, cancellationToken);

        public override ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    // Runs the callback that the real consumer registered.
    private sealed class FakeProcessor : ServiceBusProcessor
    {
        public Task DeliverAsync(ProcessMessageEventArgs args) => OnProcessMessageAsync(args);

        // DisposeAsync calls this.
        public override Task CloseAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class FakeReceiver : ServiceBusReceiver
    {
        public int Completed { get; private set; }

        public override Task CompleteMessageAsync(
            ServiceBusReceivedMessage message, CancellationToken cancellationToken = default)
        {
            Completed++;
            return Task.CompletedTask;
        }
    }

    // Keeps what the relay and the consumer log, and copies it to the test output.
    private sealed class LogRecorder(string app, ITestOutputHelper output) : ILoggerProvider
    {
        private readonly ConcurrentQueue<string> _messages = new();

        public IReadOnlyCollection<string> Messages => _messages;

        public ILogger CreateLogger(string categoryName) =>
            new Logger(this, categoryName == typeof(OutboxRelay).FullName ||
                             categoryName == typeof(QuoteEventConsumer).FullName);

        public void Dispose()
        {
        }

        private sealed class Logger(LogRecorder recorder, bool isRecorded) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => isRecorded;

            public void Log<TState>(
                LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (!isRecorded)
                    return;

                var message = formatter(state, exception);
                recorder._messages.Enqueue(message);
                recorder.Write(logLevel, message, exception);
            }
        }

        private void Write(LogLevel level, string message, Exception? exception) =>
            output.WriteLine(
                $"    {app} {level}: {message}{(exception is null ? "" : $" <- {exception.Message}")}");
    }

    private static TaskCompletionSource NewSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);
}

// A temporary SQLite file per test; needs no Docker.
public sealed class SqliteOutboxCrashRecoveryTests(ITestOutputHelper output)
    : OutboxCrashRecoveryTests(output), IAsyncLifetime
{
    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"piece2-crash-{Guid.NewGuid():N}.db");

    protected override string Provider => "Sqlite";
    protected override string ConnectionString => $"Data Source={_dbPath}";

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
public sealed class SqlServerOutboxCrashRecoveryTests(
    SqlServerContainerFixture sqlServer, ITestOutputHelper output)
    : OutboxCrashRecoveryTests(output), IAsyncLifetime
{
    // Used for its database name and cleanup; its own app is never started.
    private readonly QuotesApiFactory _factory = new(sqlServer);

    protected override string Provider => "SqlServer";
    protected override string ConnectionString => _factory.ConnectionString;

    public async Task InitializeAsync()
    {
        await using var db = CreateDb();
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();
}
