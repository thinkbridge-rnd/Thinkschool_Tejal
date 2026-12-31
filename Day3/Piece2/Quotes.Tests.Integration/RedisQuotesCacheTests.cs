using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Piece2.Models;
using Piece2.Outbox;
using Piece2.Repositories;
using Quotes.Tests.Integration.Infrastructure;

namespace Quotes.Tests.Integration;

// Quote pages cached in a real Redis, over SQLite. Needs Docker, but not SQL Server.
public sealed class RedisQuotesCacheTests : IAsyncLifetime
{
    // Only stops a broken test from hanging; no test waits this long when it passes.
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"piece2-redis-{Guid.NewGuid():N}.db");

    private readonly byte[] _signingKey = RandomNumberGenerator.GetBytes(32);
    private readonly RedisServer _redis = new();
    private readonly List<App> _apps = [];

    public Task InitializeAsync() => _redis.StartAsync();

    public async Task DisposeAsync()
    {
        foreach (var app in _apps)
            await app.DisposeAsync();

        await _redis.DisposeAsync();
        SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
    }

    [Fact]
    public async Task SecondRead_IsAHit_AndARestartedAppReusesThePageFromRedis()
    {
        await SeedAsync("Text");
        var app = Start();

        (await app.GetTextsAsync()).Should().Equal("Text");
        (await app.GetTextsAsync()).Should().Equal("Text");
        app.Loads.Count.Should().Be(1);
        await UntilPageIsInRedisAsync();

        // A new process has an empty memory cache, so only Redis can answer without a load.
        await app.DisposeAsync();
        var restarted = Start();
        (await restarted.GetTextsAsync()).Should().Equal("Text");
        restarted.Loads.Count.Should().Be(0, "the page came from Redis");
    }

    [Fact]
    public async Task ConcurrentMisses_QueryTheDatabaseOnce()
    {
        var app = Start();
        await app.CreateQuoteAsync("Text");
        app.Loads.HoldNext();

        var reads = Enumerable.Range(0, 50).Select(_ => app.GetTextsAsync()).ToArray();
        await app.Loads.HasRead.WaitAsync(Timeout);
        app.Loads.Release();

        (await Task.WhenAll(reads).WaitAsync(Timeout)).Should().OnlyContain(texts => texts.Single() == "Text");
        app.Loads.Count.Should().Be(1);
    }

    [Fact]
    public async Task SuccessfulWrites_AreVisibleToTheNextRead()
    {
        var app = Start();
        (await app.GetTextsAsync()).Should().BeEmpty();

        var id = await app.CreateQuoteAsync("Created");
        (await app.GetTextsAsync()).Should().Equal("Created");

        (await app.SendAsync(HttpMethod.Put, $"/api/quotes/{id}", "Updated")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await app.GetTextsAsync()).Should().Equal("Updated");

        (await app.SendAsync(HttpMethod.Delete, $"/api/quotes/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await app.GetTextsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Write_InvalidatesThePageStoredInRedis()
    {
        var id = await SeedAsync("Deleted");
        var app = Start();
        (await app.GetTextsAsync()).Should().Equal("Deleted");
        await UntilPageIsInRedisAsync();

        (await app.SendAsync(HttpMethod.Delete, $"/api/quotes/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await app.DisposeAsync();

        // The restarted app uses the same key again, so only the removed tag protects it.
        (await Start().GetTextsAsync()).Should().BeEmpty();
    }

    // ---------- helpers ----------

    // Writes through an app that then stops, so the next one starts with an empty memory cache.
    private async Task<Guid> SeedAsync(string text)
    {
        var app = Start();
        var id = await app.CreateQuoteAsync(text);
        await app.DisposeAsync();
        return id;
    }

    private App Start()
    {
        var app = new App(_dbPath, _redis.ConnectionString, _signingKey);
        _apps.Add(app);
        return app;
    }

    // HybridCache writes to Redis in the background, after it has answered.
    private async Task UntilPageIsInRedisAsync()
    {
        using var timeout = new CancellationTokenSource(Timeout);

        while (await _redis.CliAsync("KEYS", "piece2:quotes:v*:page:*") == "")
            await Task.Delay(20, timeout.Token);
    }

    private sealed class App : IAsyncDisposable
    {
        private readonly WebApplicationFactory<Program> _factory;
        private readonly HttpClient _client;
        private readonly byte[] _signingKey;

        public App(string dbPath, string redis, byte[] signingKey)
        {
            _signingKey = signingKey;
            _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            {
                b.UseEnvironment("Testing");
                b.UseSetting("Jwt:SecretKey", Convert.ToBase64String(signingKey));
                b.UseSetting("ConnectionStrings:Quotes", $"Data Source={dbPath}");
                b.UseSetting("ConnectionStrings:Redis", redis);
                b.ConfigureTestServices(services =>
                    services.AddScoped<IQuoteRepositories>(provider => new ObservedRepository(
                        ActivatorUtilities.CreateInstance<QuoteRepositories>(provider), Loads)));
            });
            _client = _factory.CreateClient();
        }

        public PageLoads Loads { get; } = new();

        public async Task<List<string>> GetTextsAsync() =>
            (await _client.GetFromJsonAsync<PageDto>("/api/quotes"))!.Items.Select(q => q.Text).ToList();

        public async Task<Guid> CreateQuoteAsync(string text)
        {
            var response = await SendAsync(HttpMethod.Post, "/api/quotes", text);
            response.StatusCode.Should().Be(HttpStatusCode.Created);
            return (await response.Content.ReadFromJsonAsync<ItemDto>())!.Id;
        }

        public Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string? text = null) =>
            _client.SendAsync(method, url, Token(), text is null ? null : new { author = "Author", text });

        public ValueTask DisposeAsync() => _factory.DisposeAsync();

        // An Internal token signed with the app's real test key.
        private string Token() => new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: "Piece2",
            audience: "QuotesApi",
            claims: [new Claim("sub", "owner"), new Claim("scope", "quotes.write")],
            notBefore: DateTime.UtcNow.AddMinutes(-1),
            expires: DateTime.UtcNow.AddMinutes(10),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(_signingKey), SecurityAlgorithms.HmacSha256)));
    }

    private sealed record ItemDto(Guid Id, string Text);

    private sealed record PageDto(List<ItemDto> Items);

    // Counts page loads from the database, and can hold one open after it has read.
    private sealed class PageLoads
    {
        private readonly TaskCompletionSource _hasRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _hold;
        private int _count;

        public int Count => Volatile.Read(ref _count);
        public Task HasRead => _hasRead.Task;

        public void HoldNext() => Volatile.Write(ref _hold, 1);
        public void Release() => _release.SetResult();

        public async Task AfterReadAsync(CancellationToken ct)
        {
            Interlocked.Increment(ref _count);

            if (Interlocked.Exchange(ref _hold, 0) == 0)
                return;

            _hasRead.SetResult();
            await _release.Task.WaitAsync(ct);
        }
    }

    private sealed class ObservedRepository(IQuoteRepositories inner, PageLoads loads) : IQuoteRepositories
    {
        public async Task<(List<Quote> items, int totalCount)> GetPagedAsync(
            int page, int size, CancellationToken ct)
        {
            var result = await inner.GetPagedAsync(page, size, ct);
            await loads.AfterReadAsync(ct);
            return result;
        }

        public Task<Quote> AddAsync(Quote quote, OutboxMessage outboxMessage, CancellationToken ct) =>
            inner.AddAsync(quote, outboxMessage, ct);

        public Task<Quote?> GetByIdAsync(Guid id, CancellationToken ct) => inner.GetByIdAsync(id, ct);

        public Task<List<Quote>?> GetByIdsAsync(IEnumerable<Guid> quoteIds, CancellationToken ct) =>
            inner.GetByIdsAsync(quoteIds, ct);

        public Task UpdateAsync(Quote quote, CancellationToken ct) => inner.UpdateAsync(quote, ct);

        public Task<bool> DeleteAsync(Guid id, CancellationToken ct) => inner.DeleteAsync(id, ct);
    }
}
