using Microsoft.Extensions.Caching.Hybrid;

namespace Piece2.Caching;

// Drops every cached quote page after a quote was created, updated or deleted.
public sealed class CacheInvalidationService(
    HybridCache cache,
    QuotesCacheVersion version,
    ILogger<CacheInvalidationService> logger)
{
    // Call only after the save succeeded. Takes no token and never throws: the write is already
    // committed, so neither a client disconnect nor a cache failure may affect it.
    public async Task InvalidateQuotesAsync()
    {
        // First: from here on, reads use new keys, even while a load from before the write is running.
        version.Advance();

        try
        {
            await cache.RemoveByTagAsync(
                QuotesPageQueryService.CacheTag, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogError(
                ex,
                "Could not invalidate cache tag {CacheTag}; its entries stay stored until they expire",
                QuotesPageQueryService.CacheTag);
        }
    }
}
