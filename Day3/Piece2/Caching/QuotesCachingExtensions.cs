namespace Piece2.Caching;

public static class QuotesCachingExtensions
{
    // Connection string name; as an environment variable: ConnectionStrings__Redis.
    public const string RedisConnectionName = "Redis";

    // HybridCache looks in memory first, then in Redis, then loads from the database.
    // Without a Redis connection string pages are cached in memory only.
    public static IServiceCollection AddQuotesCaching(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var redis = configuration.GetConnectionString(RedisConnectionName);

        // HybridCache uses a registered IDistributedCache as its second level.
        if (!string.IsNullOrWhiteSpace(redis))
            services.AddStackExchangeRedisCache(options =>
            {
                options.Configuration = redis;
                options.InstanceName = "piece2:";
            });

        services.AddHybridCache();
        // Singleton: a cached load is shared by requests, so it opens its own scope for the DbContext.
        services.AddSingleton<QuotesPageQueryService>();
        services.AddSingleton<CacheInvalidationService>();
        services.AddSingleton<QuotesCacheVersion>();

        return services;
    }
}
