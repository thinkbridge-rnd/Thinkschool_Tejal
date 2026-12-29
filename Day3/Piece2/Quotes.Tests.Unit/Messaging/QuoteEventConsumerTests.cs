using System.Collections.Concurrent;
using Azure.Messaging.ServiceBus;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Piece2.Data;
using Piece2.Extensions;
using Piece2.Messaging;

namespace Quotes.Tests.Unit.Messaging;

// The consumer as AddInfrastructure registers it, with the real handlers and a SQLite file.
// Only the Service Bus client is fake: tests deliver messages by calling the processors' callbacks.
public sealed class QuoteEventConsumerTests : IAsyncLifetime
{
    private const string Audit = "audit";
    private const string Notifications = "notifications";

    // Only stops a broken test from hanging; no test waits this long when it passes.
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"piece2-consumer-{Guid.NewGuid():N}.db");

    private readonly Dictionary<string, FakeProcessor> _processors = [];
    private readonly ServiceBusClient _client = Substitute.For<ServiceBusClient>();
    private readonly ServiceBusReceiver _receiver = Substitute.For<ServiceBusReceiver>();
    private readonly LogRecorder _logs = new();
    private readonly ServiceProvider _services;
    private readonly QuoteEventConsumer _consumer;

    public QuoteEventConsumerTests()
    {
        _client.CreateProcessor("quote-events", Arg.Any<string>(), Arg.Any<ServiceBusProcessorOptions>())
            .Returns(call => _processors[call.ArgAt<string>(1)] =
                new FakeProcessor(call.Arg<ServiceBusProcessorOptions>()));

        _services = CreateServices("unused.servicebus.windows.net")
            .Replace(ServiceDescriptor.Singleton(_client))
            .BuildServiceProvider(validateScopes: true);
        _consumer = _services.GetServices<IHostedService>().OfType<QuoteEventConsumer>().Single();
    }

    private IServiceCollection CreateServices(string serviceBusNamespace) =>
        new ServiceCollection()
            .AddLogging(logging => logging.AddProvider(_logs))
            .AddInfrastructure(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Quotes"] = $"Data Source={_dbPath}",
                    ["ServiceBus:FullyQualifiedNamespace"] = serviceBusNamespace,
                    ["ServiceBus:TopicName"] = "quote-events"
                })
                .Build());

    public Task InitializeAsync() => WithDb(db => db.Database.MigrateAsync());

    public async Task DisposeAsync()
    {
        await _services.DisposeAsync();
        SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
    }

    [Fact]
    public void AddInfrastructure_ServiceBusDisabled_RegistersNoConsumer()
    {
        CreateServices(serviceBusNamespace: "")
            .Should().NotContain(s => s.ImplementationType == typeof(QuoteEventConsumer));
    }

    [Fact]
    public void Constructor_CreatesOneProcessorPerSubscription_WithManualCompletionAndTwoCalls()
    {
        _processors.Keys.Should().BeEquivalentTo(Audit, Notifications);
        _processors.Values.Should().OnlyContain(p =>
            !p.Options.AutoCompleteMessages &&
            p.Options.MaxConcurrentCalls == 2 &&
            p.Options.MaxAutoLockRenewalDuration == TimeSpan.FromMinutes(2) &&
            p.Options.ReceiveMode == ServiceBusReceiveMode.PeekLock);
    }

    [Theory]
    [InlineData(Audit, 1, 0)]
    [InlineData(Notifications, 0, 1)]
    public async Task ProcessMessage_Valid_RunsOnlyThatSubscriptionsHandler_AndCompletes(
        string subscription, int audits, int notifications)
    {
        // Arrange
        var message = CreateMessage();

        // Act
        await DeliverAsync(subscription, message);

        // Assert
        await AssertRowCountsAsync(processed: 1, audits, notifications);
        await AssertOnlyCompletedAsync(message);
    }

    [Theory]
    [InlineData(Audit, 1, 0)]
    [InlineData(Notifications, 0, 1)]
    public async Task ProcessMessage_Duplicate_IsCompletedWithoutASecondEffect(
        string subscription, int audits, int notifications)
    {
        // Arrange
        var quoteId = Guid.NewGuid();
        var first = CreateMessage(quoteId);
        var duplicate = CreateMessage(quoteId);

        // Act
        await DeliverAsync(subscription, first);
        await DeliverAsync(subscription, duplicate);

        // Assert
        await AssertRowCountsAsync(processed: 1, audits, notifications);
        await AssertOnlyCompletedAsync(first, duplicate);
    }

    [Theory]
    [InlineData(Audit, "DROP TABLE QuoteAuditEntries")]
    [InlineData(Notifications, "DROP TABLE QuoteNotifications")]
    public async Task ProcessMessage_HandlerFails_ThrowsAndSettlesNothing(string subscription, string dropTable)
    {
        // Arrange: without its table, the handler's insert fails in the database.
        var message = CreateMessage();
        await WithDb(db => db.Database.ExecuteSqlRawAsync(dropTable));

        // Act
        var act = () => DeliverAsync(subscription, message);

        // Assert: the processor abandons a message whose callback throws, which causes the retry.
        await act.Should().ThrowAsync<DbUpdateException>();
        _receiver.ReceivedCalls().Should().BeEmpty();
        await WithDb(async db => (await db.ProcessedMessages.CountAsync()).Should().Be(0));
        _logs.Entries.Should().Contain(e =>
            e.Level == LogLevel.Warning &&
            e.Message.Contains(message.MessageId) && e.Message.Contains(subscription));
    }

    [Fact]
    public async Task ProcessMessage_CompletionFails_Throws_AndTheRedeliveryHasNoSecondEffect()
    {
        // Arrange
        var quoteId = Guid.NewGuid();
        _receiver.CompleteMessageAsync(Arg.Any<ServiceBusReceivedMessage>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => Task.FromException(new ServiceBusException(
                    "Test lock lost", ServiceBusFailureReason.MessageLockLost)),
                _ => Task.CompletedTask);

        // Act
        var firstDelivery = () => DeliverAsync(Audit, CreateMessage(quoteId));

        // Assert
        await firstDelivery.Should().ThrowAsync<ServiceBusException>();
        await DeliverAsync(Audit, CreateMessage(quoteId));
        await AssertRowCountsAsync(processed: 1, audits: 1, notifications: 0);
    }

    public static TheoryData<string> InvalidBodies => new()
    {
        "",
        "not json",
        "null",
        "{}",
        """{"MessageId":"id-1","QuoteId":"not-a-guid","Author":"Ada"}""",
        """{"MessageId":"id-1","QuoteId":"00000000-0000-0000-0000-000000000000","Author":"Ada"}""",
        """{"MessageId":"id-1","QuoteId":"5c1f2a4e-6f0b-4a55-9d0e-3f1f6a1f7b10","Author":" "}""",
        """{"MessageId":"other-id","QuoteId":"5c1f2a4e-6f0b-4a55-9d0e-3f1f6a1f7b10","Author":"Ada"}"""
    };

    [Theory]
    [MemberData(nameof(InvalidBodies))]
    public async Task ProcessMessage_Malformed_IsDeadLetteredOnTheFirstDelivery(string body)
    {
        // Arrange
        var message = ServiceBusModelFactory.ServiceBusReceivedMessage(
            BinaryData.FromString(body), messageId: "id-1", deliveryCount: 1);

        // Act
        await DeliverAsync(Audit, message);

        // Assert
        await _receiver.Received(1).DeadLetterMessageAsync(
            message, "InvalidMessage", Arg.Is<string>(reason => reason.Length > 0), CancellationToken.None);
        _receiver.ReceivedCalls().Should().ContainSingle("it must not be completed as well");
        await AssertRowCountsAsync(processed: 0, audits: 0, notifications: 0);
        _logs.Entries.Should().Contain(e =>
            e.Level == LogLevel.Error && e.Message.Contains("id-1") && e.Message.Contains(Audit));
    }

    [Theory]
    [InlineData(Audit, 2, 0)]
    [InlineData(Notifications, 0, 2)]
    public async Task ProcessMessage_TwoAtOnce_RunIndependently(
        string subscription, int audits, int notifications)
    {
        // Arrange: neither message can complete until both have been handled.
        var bothHandled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handled = 0;
        _receiver.CompleteMessageAsync(Arg.Any<ServiceBusReceivedMessage>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                if (Interlocked.Increment(ref handled) == 2)
                    bothHandled.SetResult();

                return bothHandled.Task;
            });
        var first = CreateMessage();
        var second = CreateMessage();

        // Act
        await Task.WhenAll(
                Task.Run(() => DeliverAsync(subscription, first)),
                Task.Run(() => DeliverAsync(subscription, second)))
            .WaitAsync(Timeout);

        // Assert
        await AssertRowCountsAsync(processed: 2, audits, notifications);
        await AssertOnlyCompletedAsync(first, second);
    }

    [Fact]
    public async Task ProcessMessage_AppIsStopping_CancelsTheHandlerAndSettlesNothing()
    {
        // Act
        var act = () => DeliverAsync(Audit, CreateMessage(), new CancellationToken(canceled: true));

        // Assert
        await act.Should().ThrowAsync<OperationCanceledException>();
        _receiver.ReceivedCalls().Should().BeEmpty();
        await AssertRowCountsAsync(processed: 0, audits: 0, notifications: 0);
    }

    [Theory]
    [InlineData(Audit)]
    [InlineData(Notifications)]
    public async Task ProcessError_IsLoggedWithSubscriptionSourceAndException(string subscription)
    {
        // Arrange
        var failure = new InvalidOperationException("Test failure");

        // Act
        await _processors[subscription].RaiseErrorAsync(new ProcessErrorEventArgs(
            failure, ServiceBusErrorSource.Receive, "unused", "unused", CancellationToken.None));

        // Assert
        var entry = _logs.Entries.Should().ContainSingle(e => e.Level == LogLevel.Error).Subject;
        entry.Exception.Should().BeSameAs(failure);
        entry.Message.Should().Contain(subscription).And.Contain("Receive");
    }

    [Fact]
    public async Task Lifecycle_StartsStopsAndDisposesBothProcessors_ButNotTheClient()
    {
        await _consumer.StartAsync(CancellationToken.None);
        _processors.Values.Should().OnlyContain(p => p.Started == 1 && p.Stopped == 0);

        await _consumer.StopAsync(CancellationToken.None);
        _processors.Values.Should().OnlyContain(p => p.Stopped == 1 && p.Closed == 0);

        await _consumer.DisposeAsync();
        _processors.Values.Should().OnlyContain(p => p.Closed == 1);
        await _client.DidNotReceive().DisposeAsync();
    }

    [Fact]
    public async Task StopAsync_OneProcessorFailsToStop_StillStopsTheOther_AndThrows()
    {
        // Arrange
        await _consumer.StartAsync(CancellationToken.None);
        _processors[Audit].StopFailure = new InvalidOperationException("Test failure");

        // Act
        var act = () => _consumer.StopAsync(CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>();
        _processors[Notifications].Stopped.Should().Be(1);
    }

    // ---------- helpers ----------

    // A message as the app's own publisher builds it.
    private static ServiceBusReceivedMessage CreateMessage(Guid? quoteId = null)
    {
        var message = QuoteCreatedMessage.Create(quoteId ?? Guid.NewGuid(), "Ada Lovelace");

        return ServiceBusModelFactory.ServiceBusReceivedMessage(
            BinaryData.FromObjectAsJson(message), messageId: message.MessageId, deliveryCount: 1);
    }

    private Task DeliverAsync(
        string subscription, ServiceBusReceivedMessage message, CancellationToken ct = default) =>
        _processors[subscription].DeliverAsync(new ProcessMessageEventArgs(message, _receiver, ct));

    private async Task AssertOnlyCompletedAsync(params ServiceBusReceivedMessage[] messages)
    {
        foreach (var message in messages)
            await _receiver.Received(1).CompleteMessageAsync(message, CancellationToken.None);

        _receiver.ReceivedCalls().Should().HaveCount(messages.Length);
    }

    private Task AssertRowCountsAsync(int processed, int audits, int notifications) =>
        WithDb(async db =>
        {
            (await db.ProcessedMessages.CountAsync()).Should().Be(processed);
            (await db.QuoteAuditEntries.CountAsync()).Should().Be(audits);
            (await db.QuoteNotifications.CountAsync()).Should().Be(notifications);
        });

    private async Task WithDb(Func<QuotesDbContext, Task> action)
    {
        await using var scope = _services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<QuotesDbContext>());
    }

    private sealed class FakeProcessor(ServiceBusProcessorOptions options) : ServiceBusProcessor
    {
        public ServiceBusProcessorOptions Options { get; } = options;
        public int Started { get; private set; }
        public int Stopped { get; private set; }
        public int Closed { get; private set; }
        public Exception? StopFailure { get; set; }

        public Task DeliverAsync(ProcessMessageEventArgs args) => OnProcessMessageAsync(args);

        public Task RaiseErrorAsync(ProcessErrorEventArgs args) => OnProcessErrorAsync(args);

        public override Task StartProcessingAsync(CancellationToken cancellationToken = default)
        {
            Started++;
            return Task.CompletedTask;
        }

        public override Task StopProcessingAsync(CancellationToken cancellationToken = default)
        {
            Stopped++;
            return StopFailure is null ? Task.CompletedTask : Task.FromException(StopFailure);
        }

        // DisposeAsync calls this.
        public override Task CloseAsync(CancellationToken cancellationToken = default)
        {
            Closed++;
            return Task.CompletedTask;
        }
    }

    private sealed record LogEntry(LogLevel Level, string Message, Exception? Exception);

    // Keeps only what the consumer itself logs.
    private sealed class LogRecorder : ILoggerProvider
    {
        public ConcurrentQueue<LogEntry> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) =>
            new Logger(categoryName == typeof(QuoteEventConsumer).FullName ? Entries : null);

        public void Dispose()
        {
        }

        private sealed class Logger(ConcurrentQueue<LogEntry>? entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter) =>
                entries?.Enqueue(new LogEntry(logLevel, formatter(state, exception), exception));
        }
    }
}
