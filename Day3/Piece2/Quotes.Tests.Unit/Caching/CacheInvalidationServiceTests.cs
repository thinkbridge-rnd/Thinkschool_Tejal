using FluentAssertions;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Piece2.Caching;

namespace Quotes.Tests.Unit.Caching;

public class CacheInvalidationServiceTests
{
    private readonly HybridCache _cache = Substitute.For<HybridCache>();
    private readonly QuotesCacheVersion _version = new();
    private readonly ILogger<CacheInvalidationService> _logger =
        Substitute.For<ILogger<CacheInvalidationService>>();

    [Fact]
    public async Task InvalidateQuotesAsync_AdvancesTheVersionAndRemovesTheQuotesTagWithoutACancellableToken()
    {
        // Act
        await new CacheInvalidationService(_cache, _version, _logger).InvalidateQuotesAsync();

        // Assert
        await _cache.Received(1).RemoveByTagAsync("quotes", CancellationToken.None);
        _version.Current.Should().Be(1);
        _logger.ReceivedCalls().Should().BeEmpty();
    }

    [Theory]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(OperationCanceledException))]
    public async Task InvalidateQuotesAsync_CacheFails_AdvancesTheVersionAndLogsWithoutThrowing(Type type)
    {
        // Arrange
        var failure = (Exception)Activator.CreateInstance(type)!;
        _cache.RemoveByTagAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Throws(failure);
        var service = new CacheInvalidationService(_cache, _version, _logger);

        // Act
        await service.Invoking(s => s.InvalidateQuotesAsync()).Should().NotThrowAsync();

        // Assert: the version still advances, so reads do not depend on the tag removal.
        _version.Current.Should().Be(1);
        var arguments = _logger.ReceivedCalls().Should().ContainSingle().Subject.GetArguments();
        arguments.Should().Contain(LogLevel.Error).And.Contain(failure);
    }
}
