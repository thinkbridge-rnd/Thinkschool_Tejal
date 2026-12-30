using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Piece2.Data;
using Piece2.Messaging;
using Piece2.Outbox;
using Piece2.Services;

namespace Tests.Integration;

// The QuoteCreated event that POST /api/quotes saves in the outbox. Only the outbox relay publishes
// it. The publisher is a fake, so no broker is needed.
public sealed class QuoteCreatedOutboxTests : IDisposable
{
    private const string WriteScope = "quotes.write";

    // Only stops a broken test from hanging; no test waits this long when it passes.
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"piece2-outbox-{Guid.NewGuid():N}.db");

    private readonly byte[] _signingKey = RandomNumberGenerator.GetBytes(32);
    private readonly RecordingQueue _queue = new();
    private readonly FakePublisher _publisher = new();
    private WebApplicationFactory<Program>? _factory;

    public void Dispose()
    {
        _factory?.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
    }

    [Fact]
    public async Task Post_ValidQuote_SavesAPendingOutboxMessage_AndEnqueuesOnlyTheAuditTask()
    {
        // Arrange: a publisher is registered, as it is when Service Bus is configured.
        using var client = CreateClient(_queue);

        // Act
        var response = await Post(client, WriteScope, "  Ada Lovelace  ");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var quote = (await response.Content.ReadFromJsonAsync<QuoteDto>())!;
        var outboxMessage = (await OutboxMessages()).Should().ContainSingle().Subject;
        outboxMessage.Type.Should().Be("QuoteCreated");
        outboxMessage.SentAt.Should().BeNull();
        JsonSerializer.Deserialize<QuoteCreatedMessage>(outboxMessage.Payload)
            .Should().Be(ExpectedEvent(quote));

        // Run the queued work as the worker does: it is the audit entry and publishes nothing.
        var workItem = _queue.Items.Should().ContainSingle().Subject;
        await using var scope = _factory!.Services.CreateAsyncScope();
        await workItem(scope.ServiceProvider, CancellationToken.None);
        _publisher.Published.Should().BeEmpty();
    }

    [Fact]
    public async Task Post_WithTheRelayRunning_PublishesTheEventExactlyOnce()
    {
        // Arrange: the real queue and worker, and the relay that Service Bus configuration adds.
        using var client = CreateClient(queue: null, runRelay: true);

        // Act
        var response = await Post(client, WriteScope, "Ada Lovelace");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var quote = (await response.Content.ReadFromJsonAsync<QuoteDto>())!;
        using var timeout = new CancellationTokenSource(Timeout);
        while ((await OutboxMessages()).Single().SentAt is null)
            await Task.Delay(50, timeout.Token);

        _publisher.Published.Should().Equal(ExpectedEvent(quote));
    }

    [Theory]
    [InlineData(null, "Ada Lovelace", HttpStatusCode.Unauthorized)]
    [InlineData("quotes.read", "Ada Lovelace", HttpStatusCode.Forbidden)]
    [InlineData(WriteScope, "   ", HttpStatusCode.BadRequest)]
    public async Task Post_RejectedRequest_SavesNoOutboxMessage(
        string? scope, string author, HttpStatusCode expected)
    {
        // Arrange
        using var client = CreateClient(_queue);

        // Act
        var response = await Post(client, scope, author);

        // Assert
        response.StatusCode.Should().Be(expected);
        (await OutboxMessages()).Should().BeEmpty();
        _queue.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task Post_OutboxInsertFails_Returns500_SavesNoQuote_AndEnqueuesNothing()
    {
        // Arrange: without its table, the insert fails in the database.
        using var client = CreateClient(_queue);
        await WithDb(db => db.Database.ExecuteSqlRawAsync("DROP TABLE OutboxMessages"));

        // Act
        var response = await Post(client, WriteScope, "Ada Lovelace");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        await WithDb(async db => (await db.Quotes.CountAsync()).Should().Be(0));
        _queue.Items.Should().BeEmpty();
    }

    // ---------- helpers ----------

    // queue: null keeps the real queue and worker.
    private HttpClient CreateClient(IBackgroundTaskQueue? queue, bool runRelay = false)
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Testing");
            b.UseSetting("Jwt:SecretKey", Convert.ToBase64String(_signingKey));
            b.UseSetting("ConnectionStrings:Quotes", $"Data Source={_dbPath}");
            b.UseSetting("ServiceBus:FullyQualifiedNamespace", "");
            b.ConfigureTestServices(services =>
            {
                services.AddSingleton<IQuoteEventPublisher>(_publisher);

                if (queue is not null)
                    services.Replace(ServiceDescriptor.Singleton(queue));

                if (runRelay)
                {
                    services.AddSingleton(
                        Options.Create(new OutboxRelayOptions { PollingIntervalSeconds = 1 }));
                    services.AddHostedService<OutboxRelay>();
                }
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

    private static QuoteCreatedMessage ExpectedEvent(QuoteDto quote) =>
        new($"quote-created:{quote.Id}", quote.Id, "Ada Lovelace");

    private async Task<List<OutboxMessage>> OutboxMessages()
    {
        List<OutboxMessage> messages = [];
        await WithDb(async db => messages = await db.OutboxMessages.ToListAsync());
        return messages;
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

        public Task PublishAsync(QuoteCreatedMessage message, CancellationToken ct)
        {
            Published.Enqueue(message);
            return Task.CompletedTask;
        }
    }

    // Keeps the work items instead of handing them to the worker, so tests can inspect them.
    private sealed class RecordingQueue : IBackgroundTaskQueue
    {
        public ConcurrentQueue<Func<IServiceProvider, CancellationToken, Task>> Items { get; } = new();

        public ValueTask EnqueueAsync(
            Func<IServiceProvider, CancellationToken, Task> workItem, CancellationToken ct)
        {
            Items.Enqueue(workItem);
            return ValueTask.CompletedTask;
        }

        public async ValueTask<Func<IServiceProvider, CancellationToken, Task>> DequeueAsync(
            CancellationToken ct)
        {
            await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, ct);
            throw new InvalidOperationException("Unreachable: the delay only ends by cancellation.");
        }
    }
}
