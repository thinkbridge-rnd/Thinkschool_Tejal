using System.Diagnostics;
using Microsoft.Extensions.Caching.Hybrid;
using Piece2.Repositories;

namespace Piece2.Caching;

// Cached read of one page of quotes, between GET /api/quotes and the repository.
// Singleton: one load can serve several concurrent requests, so it must not depend on the
// services of any one of them.
public sealed class QuotesPageQueryService(
    HybridCache cache,
    QuotesCacheVersion version,
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration)
{
    public const string CacheTag = "quotes";

    // Default true. False reads every page from the database: the "before" of the benchmark.
    public const string EnabledKey = "QuotesCache:Enabled";

    private static readonly string[] Tags = [CacheTag];

    private static readonly HybridCacheEntryOptions EntryOptions = new()
    {
        Expiration = TimeSpan.FromSeconds(60),
        LocalCacheExpiration = TimeSpan.FromSeconds(60)
    };

    private readonly bool _enabled = configuration.GetValue(EnabledKey, defaultValue: true);

    public static string CacheKey(long version, int page, int size) =>
        $"quotes:v{version}:page:{page}:size:{size}";

    // page and size must already be validated: every distinct pair becomes a cache entry.
    // ct cancels only this caller's wait, not a load that other callers are waiting for.
    public async ValueTask<CachedQuotesPage> GetPageAsync(int page, int size, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(size, 100);

        var state = new LoadState(scopeFactory, page, size, Activity.Current);

        if (!_enabled)
            return await LoadAsync(state, ct);

        // Stampede protection: concurrent misses on one key share a single load.
        return await cache.GetOrCreateAsync(
            CacheKey(version.Current, page, size),
            state,
            // static: cannot capture ct or anything else from the request.
            static (state, loadToken) => LoadAsync(state, loadToken),
            EntryOptions,
            Tags,
            ct);
    }

    // For a cached load, loadToken comes from HybridCache and is cancelled only when every waiting
    // caller has gone.
    private static async ValueTask<CachedQuotesPage> LoadAsync(
        LoadState state, CancellationToken loadToken)
    {
        // HybridCache can run this on another thread without the caller's context. Restore the
        // trace, so database spans and logs stay under the request that started the load.
        Activity.Current = state.Parent;

        // Its own scope: the DbContext of the request that started the load is disposed when that
        // request ends, which can be before the load does.
        await using var scope = state.ScopeFactory.CreateAsyncScope();

        var (items, totalCount) = await scope.ServiceProvider
            .GetRequiredService<IQuoteRepositories>()
            .GetPagedAsync(state.Page, state.Size, loadToken);

        return new CachedQuotesPage(totalCount, items.ConvertAll(CachedQuoteItem.From));
    }

    private readonly record struct LoadState(
        IServiceScopeFactory ScopeFactory, int Page, int Size, Activity? Parent);
}
