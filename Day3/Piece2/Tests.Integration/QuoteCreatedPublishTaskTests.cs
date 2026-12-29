using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Piece2.Data;
using Piece2.Messaging;
using Piece2.Services;

namespace Tests.Integration;

// The QuoteCreated event that POST /api/quotes hands to the background queue for publishing.
// The publisher is a fake, so no broker is needed.
public sealed class QuoteCreatedPublishTaskTests : IDisposable
{
    private const string WriteScope = "quotes.write";

    // Only stops a broken test from hanging; no test waits this long when it passes.
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"piece2-publish-{Guid.NewGuid():N}.db");

    private readonly byte[] _signingKey = RandomNumberGenerator.GetBytes(32);
    private readonly RecordingQueue _queue = new();
    private readonly FakePublisher _publisher = new();
    private readonly ErrorRecorder _errors = new();
    private WebApplicationFactory<Program>? _factory;

    public void Dispose()
    {
        _factory?.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
    }

    [Fact]
    public async Task Post_ValidQuote_EnqueuesPublishingAfterSaving()
    {
        // Arrange
        using var client = CreateClient(_queue, _publisher);
        var savedWhenEnqueued = new List<int>();
        _queue.OnEnqueue = async () => savedWhenEnqueued.Add(await QuoteCount());

        // Act
        var response = await Post(client, WriteScope, "  Ada Lovelace  ");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var quote = (await response.Content.ReadFromJsonAsync<QuoteDto>())!;
        savedWhenEnqueued.Should().Equal([1, 1], "the audit and publish tasks follow the save");
        _queue.Items.Should().OnlyContain(
            item => item.EnqueueToken == CancellationToken.None,
            "a client disconnect must not lose the event");
        _publisher.Published.Should().BeEmpty("the endpoint itself must not publish");

        // Run the tasks after the request, as the worker does.
        await using var scope = _factory!.Services.CreateAsyncScope();
        foreach (var (workItem, _) in _queue.Items)
            await workItem(scope.ServiceProvider, CancellationToken.None);

        _publisher.Published.Should().Equal(
            new QuoteCreatedMessage($"quote-created:{quote.Id}", quote.Id, "Ada Lovelace"));
    }

    [Fact]
    public async Task Post_ServiceBusDisabled_EnqueuesOnlyTheAuditTask()
    {
        // Arrange: no namespace is configured, so the app registers no publisher.
        using var client = CreateClient(_queue, publisher: null);

        // Act
        var response = await Post(client, WriteScope, "Ada Lovelace");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        _factory!.Services.GetService<IQuoteEventPublisher>().Should().BeNull();
        _queue.Items.Should().ContainSingle();
    }

    [Theory]
    [InlineData(null, "Ada Lovelace", HttpStatusCode.Unauthorized)]
    [InlineData("quotes.read", "Ada Lovelace", HttpStatusCode.Forbidden)]
    [InlineData(WriteScope, "   ", HttpStatusCode.BadRequest)]
    public async Task Post_RejectedRequest_EnqueuesNothing(
        string? scope, string author, HttpStatusCode expected)
    {
        // Arrange
        using var client = CreateClient(_queue, _publisher);

        // Act
        var response = await Post(client, scope, author);

        // Assert
        response.StatusCode.Should().Be(expected);
        _queue.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task Post_SaveFails_EnqueuesNothing()
    {
        // Arrange: without its table, the insert fails in the database.
        using var client = CreateClient(_queue, _publisher);
        await WithDb(db => db.Database.ExecuteSqlRawAsync("DROP TABLE Quotes"));

        // Act
        var response = await Post(client, WriteScope, "Ada Lovelace");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        _queue.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task Post_PublisherIsSlowThenFails_StillReturns201_AndTheWorkerLogsTheFailure()
    {
        // Arrange: the real queue and worker, and a publisher that waits until told to finish.
        var publishResult = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _publisher.Result = publishResult.Task;
        using var client = CreateClient(queue: null, _publisher);

        // Act: this returns although publishing cannot finish yet.
        var response = await Post(client, WriteScope, "Ada Lovelace").WaitAsync(Timeout);
        var failure = new InvalidOperationException("Test publish failure");
        publishResult.SetException(failure);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var (category, exception) = await _errors.First.WaitAsync(Timeout);
        category.Should().Be(typeof(BackgroundTaskWorker).FullName);
        exception.Should().BeSameAs(failure);
        (await QuoteCount()).Should().Be(1, "the quote stays saved");
    }

    // ---------- helpers ----------

    // queue: null keeps the real queue and worker. publisher: null leaves Service Bus disabled.
    private HttpClient CreateClient(IBackgroundTaskQueue? queue, IQuoteEventPublisher? publisher)
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Testing");
            b.UseSetting("Jwt:SecretKey", Convert.ToBase64String(_signingKey));
            b.UseSetting("ConnectionStrings:Quotes", $"Data Source={_dbPath}");
            b.UseSetting("ServiceBus:FullyQualifiedNamespace", "");
            b.ConfigureTestServices(services =>
            {
                if (publisher is not null)
                    services.AddSingleton(publisher);

                if (queue is not null)
                    services.Replace(ServiceDescriptor.Singleton(queue));
                else
                    // The app's Serilog factory logs through the static Log.Logger, which other
                    // test hosts running in parallel replace. This host needs its own factory.
                    services.Replace(ServiceDescriptor.Singleton<ILoggerFactory>(
                        _ => LoggerFactory.Create(logging => logging.AddProvider(_errors))));
            });
        });

        return _factory.CreateClient();
    }

    private async Task<HttpResponseMessage> Post(HttpClient client, string? scope, string author)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/quotes");
        request.Content = JsonContent.Create(new { author, text = "Test text" });

        if (scope is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(scope));

        return await client.SendAsync(request);
    }

    // An Internal token signed with the app's real test key.
    private string Token(string scope) =>
        new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: "Piece2",
            audience: "QuotesApi",
            claims: [new Claim("sub", Guid.NewGuid().ToString()), new Claim("scope", scope)],
            notBefore: DateTime.UtcNow.AddMinutes(-1),
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(_signingKey), SecurityAlgorithms.HmacSha256)));

    private async Task<int> QuoteCount()
    {
        var count = 0;
        await WithDb(async db => count = await db.Quotes.CountAsync());
        return count;
    }

    private async Task WithDb(Func<QuotesDbContext, Task> action)
    {
        using var scope = _factory!.Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<QuotesDbContext>());
    }

    private sealed record QuoteDto(Guid Id, string Author, string Text);

    private sealed class FakePublisher : IQuoteEventPublisher
    {
        public ConcurrentQueue<QuoteCreatedMessage> Published { get; } = new();

        public Task Result { get; set; } = Task.CompletedTask;

        public Task PublishAsync(QuoteCreatedMessage message, CancellationToken ct)
        {
            Published.Enqueue(message);
            return Result;
        }
    }

    // Keeps the work items instead of handing them to the worker, so tests can inspect them.
    private sealed class RecordingQueue : IBackgroundTaskQueue
    {
        public ConcurrentQueue<(Func<IServiceProvider, CancellationToken, Task> WorkItem,
            CancellationToken EnqueueToken)> Items { get; } = new();

        public Func<Task> OnEnqueue { get; set; } = () => Task.CompletedTask;

        public async ValueTask EnqueueAsync(
            Func<IServiceProvider, CancellationToken, Task> workItem, CancellationToken ct)
        {
            await OnEnqueue();
            Items.Enqueue((workItem, ct));
        }

        public async ValueTask<Func<IServiceProvider, CancellationToken, Task>> DequeueAsync(
            CancellationToken ct)
        {
            await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, ct);
            throw new InvalidOperationException("Unreachable: the delay only ends by cancellation.");
        }
    }

    // Reports the first error logged, with the category that logged it.
    private sealed class ErrorRecorder : ILoggerProvider
    {
        private readonly TaskCompletionSource<(string Category, Exception? Exception)> _first =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<(string Category, Exception? Exception)> First => _first.Task;

        public ILogger CreateLogger(string categoryName) => new Logger(categoryName, _first);

        public void Dispose()
        {
        }

        private sealed class Logger(
            string category,
            TaskCompletionSource<(string Category, Exception? Exception)> first) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (logLevel >= LogLevel.Error)
                    first.TrySetResult((category, exception));
            }
        }
    }
}
