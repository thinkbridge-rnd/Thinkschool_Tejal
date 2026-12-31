using FluentAssertions;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Piece2.Extensions;

namespace Quotes.Tests.Unit.Caching;

// Which cache AddInfrastructure registers. No test connects to Redis.
public class QuotesCachingRegistrationTests
{
    private static IServiceCollection CreateServices(string? redis) =>
        new ServiceCollection()
            .AddLogging()
            .AddInfrastructure(new ConfigurationBuilder()
                .AddInMemoryCollection([new("ConnectionStrings:Redis", redis)])
                .Build());

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void WithoutRedis_CachesInMemoryOnly(string? connectionString) =>
        CreateServices(connectionString)
            .Should().NotContain(s => s.ServiceType == typeof(IDistributedCache));

    [Fact]
    public async Task WithRedis_UsesARedisSecondLevel()
    {
        await using var provider = CreateServices("unused.invalid:6379").BuildServiceProvider();

        provider.GetRequiredService<IDistributedCache>().Should().BeAssignableTo<RedisCache>();
    }
}
