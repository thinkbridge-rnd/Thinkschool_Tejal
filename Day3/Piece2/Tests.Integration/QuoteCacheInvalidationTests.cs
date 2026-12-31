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
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Piece2.Data;
using Piece2.Models;
using Piece2.Outbox;
using Piece2.Repositories;

namespace Tests.Integration;

// Quote writes and the cached GET /api/quotes, through the real pipeline, HybridCache and SQLite.
public sealed class QuoteCacheInvalidationTests : IAsyncLifetime
{
    private const string WriteScope = "quotes.write";
    private const string Owner = "owner";

    // Only stops a broken test from hanging; no test waits this long when it passes.
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(10);

    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"piece2-invalidation-{Guid.NewGuid():N}.db");

    private readonly byte[] _signingKey = RandomNumberGenerator.GetBytes(32);
    private readonly SaveProbe _saves = new();
    private readonly PageLoadGate _loadGate = new();
    private RecordingCache _cache = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public Task InitializeAsync()
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Testing");
            b.UseSetting("Jwt:SecretKey", Convert.ToBase64String(_signingKey));
            b.UseSetting("ConnectionStrings:Quotes", $"Data Source={_dbPath}");
            b.ConfigureTestServices(services =>
            {
                services.ConfigureDbContext<QuotesDbContext>(o => o.AddInterceptors(_saves));

                // The app's own repository, with page loads that a test can hold open.
                services.AddScoped<IQuoteRepositories>(provider => new GatedRepository(
                    ActivatorUtilities.CreateInstance<QuoteRepositories>(provider), _loadGate));

                // The app's own HybridCache, wrapped to record invalidations.
                var realCache = services.Single(s => s.ServiceType == typeof(HybridCache)).ImplementationType!;
                services.AddSingleton<HybridCache>(provider => new RecordingCache(
                    (HybridCache)ActivatorUtilities.CreateInstance(provider, realCache), _saves));
            });
        });

        _client = _factory.CreateClient();
        _cache = (RecordingCache)_factory.Services.GetRequiredService<HybridCache>();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
    }

    // ---------- successful writes ----------

    [Fact]
    public async Task Create_InvalidatesAfterSaving_AndEveryCachedPageIsFresh()
    {
        await CreateQuote("First");
        (await GetTexts()).Should().Equal("First");
        (await GetTexts("?page=1&size=5")).Should().Equal("First");
        _cache.Reset();

        await CreateQuote("Second");

        AssertInvalidatedOnceAfterSaving();
        (await GetTexts()).Should().BeEquivalentTo("First", "Second");
        (await GetTexts("?page=1&size=5")).Should().BeEquivalentTo("First", "Second");
    }

    [Fact]
    public async Task Update_InvalidatesAfterSaving_AndTheNextReadIsFresh()
    {
        var id = await CreateQuote("Old");
        (await GetTexts()).Should().Equal("Old");
        _cache.Reset();

        (await Send(HttpMethod.Put, $"/api/quotes/{id}", Owner, Body("New")))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        AssertInvalidatedOnceAfterSaving();
        (await GetTexts()).Should().Equal("New");
    }

    [Fact]
    public async Task Delete_InvalidatesAfterSaving_AndTheNextReadIsFresh()
    {
        var id = await CreateQuote("Deleted");
        (await GetTexts()).Should().Equal("Deleted");
        _cache.Reset();

        (await Send(HttpMethod.Delete, $"/api/quotes/{id}", Owner))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        AssertInvalidatedOnceAfterSaving();
        (await GetTexts()).Should().BeEmpty();
    }

    // ---------- writes during a page load ----------

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task WriteDuringAPageLoad_LaterReadsGetTheNewData(string method)
    {
        // Arrange: a GET has read the old rows, but its load has not finished.
        var id = await CreateQuote("Old");
        _loadGate.HoldNextLoad();
        var oldRead = GetTexts();
        await _loadGate.HasRead.WaitAsync(TestTimeout);

        // Act
        var (url, body) = method switch
        {
            "POST" => ("/api/quotes", Body("New")),
            "PUT" => ($"/api/quotes/{id}", Body("New")),
            _ => ($"/api/quotes/{id}", null)
        };
        (await Send(new HttpMethod(method), url, Owner, body)).IsSuccessStatusCode.Should().BeTrue();

        _loadGate.Release();
        (await oldRead.WaitAsync(TestTimeout)).Should().Equal("Old");

        // Assert
        string[] expected = method switch
        {
            "POST" => ["Old", "New"],
            "PUT" => ["New"],
            _ => []
        };
        (await GetTexts()).Should().BeEquivalentTo(expected);
        (await GetTexts()).Should().BeEquivalentTo(expected);
    }

    // ---------- failed writes ----------

    [Theory]
    [InlineData("POST", "anonymous", HttpStatusCode.Unauthorized)]
    [InlineData("POST", "no-permission", HttpStatusCode.Forbidden)]
    [InlineData("POST", "invalid", HttpStatusCode.BadRequest)]
    [InlineData("POST", "save-fails", HttpStatusCode.InternalServerError)]
    [InlineData("PUT", "anonymous", HttpStatusCode.Unauthorized)]
    [InlineData("PUT", "no-permission", HttpStatusCode.Forbidden)]
    [InlineData("PUT", "not-owner", HttpStatusCode.Forbidden)]
    [InlineData("PUT", "not-found", HttpStatusCode.NotFound)]
    [InlineData("PUT", "invalid", HttpStatusCode.BadRequest)]
    [InlineData("PUT", "save-fails", HttpStatusCode.InternalServerError)]
    [InlineData("DELETE", "anonymous", HttpStatusCode.Unauthorized)]
    [InlineData("DELETE", "no-permission", HttpStatusCode.Forbidden)]
    [InlineData("DELETE", "not-owner", HttpStatusCode.Forbidden)]
    [InlineData("DELETE", "not-found", HttpStatusCode.NotFound)]
    [InlineData("DELETE", "save-fails", HttpStatusCode.InternalServerError)]
    public async Task FailedWrite_DoesNotInvalidate(
        string method, string failure, HttpStatusCode expected)
    {
        // Arrange
        var id = await CreateQuote("Existing");
        _cache.Reset();
        _saves.Fail = failure == "save-fails";

        var url = method == "POST"
            ? "/api/quotes"
            : $"/api/quotes/{(failure == "not-found" ? Guid.NewGuid() : id)}";
        var subject = failure switch
        {
            "anonymous" => null,
            "not-owner" => "someone-else",
            _ => Owner
        };
        var body = method == "DELETE" ? null : Body(failure == "invalid" ? "" : "Changed");

        // Act
        var response = await Send(new HttpMethod(method), url, subject, body,
            failure == "no-permission" ? "quotes.read" : WriteScope);

        // Assert
        response.StatusCode.Should().Be(expected);
        _cache.Invalidations.Should().BeEmpty();
    }

    // ---------- cache failures ----------

    [Fact]
    public async Task InvalidationFails_WritesStillSucceed_AndReadsAreStillFresh()
    {
        _cache.FailInvalidation = true;

        (await GetTexts()).Should().BeEmpty();
        var id = await CreateQuote("Created");
        (await GetTexts()).Should().Equal("Created");
        (await Send(HttpMethod.Put, $"/api/quotes/{id}", Owner, Body("Updated")))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await StoredTexts()).Should().Equal("Updated");
        (await Send(HttpMethod.Delete, $"/api/quotes/{id}", Owner))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await StoredTexts()).Should().BeEmpty();

        _cache.Invalidations.Should().HaveCount(3, "each write tried to invalidate");
    }

    // ---------- helpers ----------

    private void AssertInvalidatedOnceAfterSaving()
    {
        var invalidation = _cache.Invalidations.Should().ContainSingle().Subject;
        invalidation.Tag.Should().Be("quotes");
        invalidation.Token.Should().Be(
            CancellationToken.None, "a client disconnect must not prevent it");
        invalidation.SavesBefore.Should().Be(1, "the write must be saved first");
    }

    private static object Body(string text) => new { author = "Author", text };

    private async Task<Guid> CreateQuote(string text)
    {
        var response = await Send(HttpMethod.Post, "/api/quotes", Owner, Body(text));
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<QuoteDto>())!.Id;
    }

    private async Task<IEnumerable<string>> GetTexts(string query = "") =>
        (await _client.GetFromJsonAsync<PageDto>($"/api/quotes{query}"))!.Items.Select(q => q.Text);

    private async Task<List<string>> StoredTexts()
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<QuotesDbContext>()
            .Quotes.Where(q => !q.IsDeleted).Select(q => q.Text).ToListAsync();
    }

    private async Task<HttpResponseMessage> Send(
        HttpMethod method, string url, string? subject, object? body = null, string scope = WriteScope)
    {
        using var request = new HttpRequestMessage(method, url);

        if (subject is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(subject, scope));

        if (body is not null)
            request.Content = JsonContent.Create(body);

        return await _client.SendAsync(request);
    }

    // An Internal token signed with the app's real test key.
    private string Token(string subject, string scope) =>
        new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: "Piece2",
            audience: "QuotesApi",
            claims: [new Claim("sub", subject), new Claim("scope", scope)],
            notBefore: DateTime.UtcNow.AddMinutes(-1),
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(_signingKey), SecurityAlgorithms.HmacSha256)));

    private sealed record QuoteDto(Guid Id, string Text);

    private sealed record PageDto(List<QuoteDto> Items);

    // Counts completed saves, or makes them fail like a lost database.
    private sealed class SaveProbe : SaveChangesInterceptor
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public bool Fail { get; set; }

        public void Reset() => Volatile.Write(ref _count, 0);

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default) =>
            Fail ? throw new DbUpdateException("Simulated save failure") : ValueTask.FromResult(result);

        public override ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _count);
            return ValueTask.FromResult(result);
        }
    }

    // Holds one page load open after it has read the database.
    private sealed class PageLoadGate
    {
        private readonly TaskCompletionSource _hasRead =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _hold;

        public Task HasRead => _hasRead.Task;

        public void HoldNextLoad() => Volatile.Write(ref _hold, 1);

        public void Release() => _release.SetResult();

        public async Task AfterReadAsync(CancellationToken ct)
        {
            if (Interlocked.Exchange(ref _hold, 0) == 0)
                return;

            _hasRead.SetResult();
            await _release.Task.WaitAsync(ct);
        }
    }

    private sealed class GatedRepository(IQuoteRepositories inner, PageLoadGate gate) : IQuoteRepositories
    {
        public async Task<(List<Quote> items, int totalCount)> GetPagedAsync(
            int page, int size, CancellationToken ct)
        {
            var result = await inner.GetPagedAsync(page, size, ct);
            await gate.AfterReadAsync(ct);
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

    private sealed record Invalidation(string Tag, CancellationToken Token, int SavesBefore);

    private sealed class RecordingCache(HybridCache inner, SaveProbe saves) : HybridCache
    {
        public ConcurrentQueue<Invalidation> Invalidations { get; } = new();

        public bool FailInvalidation { get; set; }

        public void Reset()
        {
            Invalidations.Clear();
            saves.Reset();
        }

        public override ValueTask RemoveByTagAsync(string tag, CancellationToken cancellationToken = default)
        {
            Invalidations.Enqueue(new Invalidation(tag, cancellationToken, saves.Count));

            return FailInvalidation
                ? throw new InvalidOperationException("Simulated cache failure")
                : inner.RemoveByTagAsync(tag, cancellationToken);
        }

        public override ValueTask<T> GetOrCreateAsync<TState, T>(
            string key, TState state, Func<TState, CancellationToken, ValueTask<T>> factory,
            HybridCacheEntryOptions? options = null, IEnumerable<string>? tags = null,
            CancellationToken cancellationToken = default) =>
            inner.GetOrCreateAsync(key, state, factory, options, tags, cancellationToken);

        public override ValueTask SetAsync<T>(
            string key, T value, HybridCacheEntryOptions? options = null,
            IEnumerable<string>? tags = null, CancellationToken cancellationToken = default) =>
            inner.SetAsync(key, value, options, tags, cancellationToken);

        public override ValueTask RemoveAsync(string key, CancellationToken cancellationToken = default) =>
            inner.RemoveAsync(key, cancellationToken);
    }
}
