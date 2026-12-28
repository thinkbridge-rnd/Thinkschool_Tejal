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
using Piece2.Services;

namespace Tests.Integration;

// The audit log entry that POST /api/quotes hands to the background queue.
public sealed class QuoteCreatedAuditTaskTests : IDisposable
{
    private const string WriteScope = "quotes.write";

    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"piece2-audit-{Guid.NewGuid():N}.db");

    private readonly byte[] _signingKey = RandomNumberGenerator.GetBytes(32);
    private readonly RecordingQueue _queue = new();
    private readonly RecordingLoggerProvider _logs = new();
    private WebApplicationFactory<Program>? _factory;

    public void Dispose()
    {
        _factory?.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
    }

    [Fact]
    public async Task Post_ValidQuote_Returns201_AndEnqueuesOneAuditTaskAfterSaving()
    {
        // Arrange
        using var client = CreateClient(_queue);
        var savedWhenEnqueued = -1;
        _queue.OnEnqueue = async () => savedWhenEnqueued = await QuoteCount();

        // Act
        var response = await Post(client, WriteScope, "  Ada Lovelace  ");

        // Assert: the response is the same as before the task was added.
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var quote = (await response.Content.ReadFromJsonAsync<QuoteDto>())!;
        quote.Author.Should().Be("Ada Lovelace");
        response.Headers.Location.Should().Be(
            new Uri($"/api/quotes/{quote.Id}", UriKind.Relative));

        savedWhenEnqueued.Should().Be(1);
        var (workItem, enqueueToken) = _queue.Items.Should().ContainSingle().Subject;
        enqueueToken.Should().Be(
            CancellationToken.None, "a client disconnect must not lose the task");

        // Run it after the request, with nothing but logging available.
        await using var services = new ServiceCollection()
            .AddLogging(logging => logging.AddProvider(_logs))
            .BuildServiceProvider();
        _logs.AuditEntries.Should().BeEmpty("the endpoint itself must not write the entry");
        await workItem(services, CancellationToken.None);

        AssertSingleAuditEntry(quote);
    }

    [Theory]
    [InlineData(null, "Ada Lovelace", HttpStatusCode.Unauthorized)]
    [InlineData("quotes.read", "Ada Lovelace", HttpStatusCode.Forbidden)]
    [InlineData(WriteScope, "", HttpStatusCode.BadRequest)]
    [InlineData(WriteScope, "   ", HttpStatusCode.BadRequest)]
    public async Task Post_RejectedRequest_EnqueuesNothing(
        string? scope, string author, HttpStatusCode expected)
    {
        // Arrange
        using var client = CreateClient(_queue);

        // Act
        var response = await Post(client, scope, author);

        // Assert
        response.StatusCode.Should().Be(expected);
        _queue.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task Post_SaveFails_Returns500_AndEnqueuesNothing()
    {
        // Arrange: without its table, the insert fails in the database.
        using var client = CreateClient(_queue);
        await WithDb(db => db.Database.ExecuteSqlRawAsync("DROP TABLE Quotes"));

        // Act
        var response = await Post(client, WriteScope, "Ada Lovelace");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        _queue.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task Post_RealQueueAndWorker_WritesAuditEntry()
    {
        // Arrange
        using var client = CreateClient(queue: null);

        // Act
        var response = await Post(client, WriteScope, "Ada Lovelace");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var quote = (await response.Content.ReadFromJsonAsync<QuoteDto>())!;
        await _logs.AuditWritten.WaitAsync(TimeSpan.FromSeconds(10));
        AssertSingleAuditEntry(quote);
    }

    // ---------- helpers ----------

    // queue: null keeps the real queue, which the real worker reads.
    private HttpClient CreateClient(IBackgroundTaskQueue? queue)
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Testing");
            b.UseSetting("Jwt:SecretKey", Convert.ToBase64String(_signingKey));
            b.UseSetting("ConnectionStrings:Quotes", $"Data Source={_dbPath}");
            b.ConfigureTestServices(services =>
            {
                if (queue is null)
                    // The app's Serilog factory logs through the static Log.Logger, which other
                    // test hosts running in parallel replace. This host needs its own factory.
                    services.Replace(ServiceDescriptor.Singleton<ILoggerFactory>(
                        _ => LoggerFactory.Create(logging => logging.AddProvider(_logs))));
                else
                    services.Replace(ServiceDescriptor.Singleton(queue));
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

    private void AssertSingleAuditEntry(QuoteDto quote)
    {
        var entry = _logs.AuditEntries.Should().ContainSingle().Subject;
        entry.Level.Should().Be(LogLevel.Information);
        entry.Message.Should().Contain(quote.Id.ToString()).And.Contain(quote.Author);
        entry.Values["QuoteId"].Should().Be(quote.Id);
        entry.Values["Author"].Should().Be(quote.Author);
    }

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
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            throw new InvalidOperationException("Unreachable: the delay only ends by cancellation.");
        }
    }

    private sealed record LogEntry(
        LogLevel Level, string Message, IReadOnlyDictionary<string, object?> Values);

    private sealed class RecordingLoggerProvider : ILoggerProvider, ILogger
    {
        private readonly ConcurrentQueue<LogEntry> _auditEntries = new();
        private readonly TaskCompletionSource _auditWritten =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IReadOnlyCollection<LogEntry> AuditEntries => _auditEntries;

        public Task AuditWritten => _auditWritten.Task;

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var message = formatter(state, exception);

            if (!message.StartsWith("Audit:", StringComparison.Ordinal))
                return;

            var values = (IEnumerable<KeyValuePair<string, object?>>)state!;
            _auditEntries.Enqueue(new LogEntry(
                logLevel, message, values.ToDictionary(v => v.Key, v => v.Value)));
            _auditWritten.TrySetResult();
        }

        public void Dispose()
        {
        }
    }
}
