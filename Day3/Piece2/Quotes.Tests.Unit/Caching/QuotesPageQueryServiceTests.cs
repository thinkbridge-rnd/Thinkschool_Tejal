using System.Diagnostics;
using FluentAssertions;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Piece2.Caching;
using Piece2.Models;
using Piece2.Repositories;

namespace Quotes.Tests.Unit.Caching;

// The real HybridCache (in memory) over a substitute repository.
public sealed class QuotesPageQueryServiceTests : IAsyncDisposable
{
    // Only stops a broken test from hanging; no test waits this long when it passes.
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly IQuoteRepositories _repository = Substitute.For<IQuoteRepositories>();
    private readonly ServiceProvider _provider;
    private readonly QuotesPageQueryService _service;
    private int _scopesEnded;

    public QuotesPageQueryServiceTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHybridCache();
        services.AddSingleton<QuotesPageQueryService>();
        services.AddSingleton<CacheInvalidationService>();
        services.AddSingleton<QuotesCacheVersion>();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddScoped(_ => new ScopeProbe(() => Interlocked.Increment(ref _scopesEnded)));
        services.AddScoped(provider =>
        {
            provider.GetRequiredService<ScopeProbe>();
            return _repository;
        });

        // validateScopes: resolving the scoped repository without a scope would throw.
        _provider = services.BuildServiceProvider(validateScopes: true);
        _service = _provider.GetRequiredService<QuotesPageQueryService>();
    }

    public ValueTask DisposeAsync() => _provider.DisposeAsync();

    [Fact]
    public void CacheKey_ContainsVersionPageAndSize() =>
        QuotesPageQueryService.CacheKey(2, 11, 1).Should().Be("quotes:v2:page:11:size:1");

    [Fact]
    public async Task GetPageAsync_SamePageTwice_LoadsOnceAndReturnsEveryField()
    {
        var quote = CreateQuote("Text \"quoted\" <b> é");
        Returns(1, 10, quote);

        var first = await _service.GetPageAsync(1, 10, CancellationToken.None);
        var second = await _service.GetPageAsync(1, 10, CancellationToken.None);

        var expected = new CachedQuoteItem(
            quote.Id, quote.Author, quote.Text, false, quote.CreatedAt, null, null);
        first.TotalCount.Should().Be(1);
        first.Items.Should().Equal(expected);
        second.TotalCount.Should().Be(1);
        second.Items.Should().Equal(expected);
        // Kind decides whether the JSON has a "Z", and DateTime equality ignores it.
        second.Items[0].CreatedAt!.Value.Kind.Should().Be(quote.CreatedAt!.Value.Kind);
        await ReceivedLoads(1, 10, times: 1);
        _scopesEnded.Should().Be(1);
    }

    [Fact]
    public async Task GetPageAsync_DifferentPageOrSize_AreSeparateEntries()
    {
        (int Page, int Size)[] requests = [(1, 10), (2, 10), (1, 20), (1, 11), (11, 1)];

        foreach (var (page, size) in requests)
            Returns(page, size, CreateQuote($"{page}/{size}"));

        // Twice: the second round is served from the cache.
        for (var round = 0; round < 2; round++)
            foreach (var (page, size) in requests)
                (await _service.GetPageAsync(page, size, CancellationToken.None))
                    .Items.Should().ContainSingle().Which.Text.Should().Be($"{page}/{size}");

        foreach (var (page, size) in requests)
            await ReceivedLoads(page, size, times: 1);
    }

    [Fact]
    public async Task GetPageAsync_EntryHasQuotesTag()
    {
        Returns(1, 10, CreateQuote("Text"));
        await _service.GetPageAsync(1, 10, CancellationToken.None);

        await _provider.GetRequiredService<HybridCache>().RemoveByTagAsync("quotes");
        await _service.GetPageAsync(1, 10, CancellationToken.None);

        await ReceivedLoads(1, 10, times: 2);
    }

    [Theory]
    [InlineData(true)]  // the old load ends before the next read
    [InlineData(false)] // the next read arrives while the old load is still running
    public async Task GetPageAsync_WriteDuringALoad_LaterReadsNeverGetTheOldResult(bool oldLoadEndsFirst)
    {
        // Arrange: a load under version 0 that has already read the old data.
        var version = _provider.GetRequiredService<QuotesCacheVersion>();
        var oldLoad = BlockLoad();
        using var oldCaller = new CancellationTokenSource();
        using var newCaller = new CancellationTokenSource();
        version.Current.Should().Be(0);
        var oldRead = _service.GetPageAsync(1, 10, oldCaller.Token).AsTask();
        await oldLoad.Started.Task.WaitAsync(Timeout);

        // Act: a write commits and invalidates while that load is still running.
        Returns(1, 10, CreateQuote("New"));
        await _provider.GetRequiredService<CacheInvalidationService>().InvalidateQuotesAsync();
        version.Current.Should().Be(1);

        async Task EndOldLoad()
        {
            oldLoad.Result.SetResult(([CreateQuote("Old")], 1));
            // It began before the write, so its own caller may still see the old data.
            (await oldRead.WaitAsync(Timeout)).Items.Single().Text.Should().Be("Old");
        }

        if (oldLoadEndsFirst)
            await EndOldLoad();

        // Does not wait for the old load: WaitAsync would time out if it joined it.
        var firstNewRead = await _service.GetPageAsync(1, 10, newCaller.Token).AsTask().WaitAsync(Timeout);

        if (!oldLoadEndsFirst)
            await EndOldLoad();

        var secondNewRead = await _service.GetPageAsync(1, 10, newCaller.Token);

        // Assert
        firstNewRead.Items.Single().Text.Should().Be("New");
        secondNewRead.Items.Single().Text.Should().Be("New");
        // The old load and one new load: the second new read was a hit in version 1.
        await ReceivedLoads(1, 10, times: 2);
    }

    [Fact]
    public async Task GetPageAsync_ManyConcurrentMisses_ShareOneLoad()
    {
        var load = BlockLoad();

        // Without Redis every call runs up to the shared load before it returns, so all of them
        // are waiting for it before it is allowed to end.
        var reads = Enumerable.Range(0, 100)
            .Select(_ => _service.GetPageAsync(1, 10, CancellationToken.None).AsTask())
            .ToArray();
        await load.Started.Task.WaitAsync(Timeout);
        reads.Should().OnlyContain(read => !read.IsCompleted);

        load.Result.SetResult(([CreateQuote("Shared")], 1));

        (await Task.WhenAll(reads).WaitAsync(Timeout))
            .Should().OnlyContain(page => page.Items.Single().Text == "Shared");
        await ReceivedLoads(1, 10, times: 1);
    }

    [Fact]
    public async Task GetPageAsync_Disabled_ReadsTheDatabaseEveryTimeAndDoesNotUseTheCache()
    {
        var cache = Substitute.For<HybridCache>();
        var service = new QuotesPageQueryService(
            cache,
            new QuotesCacheVersion(),
            _provider.GetRequiredService<IServiceScopeFactory>(),
            new ConfigurationBuilder()
                .AddInMemoryCollection([new("QuotesCache:Enabled", "false")])
                .Build());
        Returns(1, 10, CreateQuote("Text"));

        await service.GetPageAsync(1, 10, CancellationToken.None);
        await service.GetPageAsync(1, 10, CancellationToken.None);

        await ReceivedLoads(1, 10, times: 2);
        cache.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task GetPageAsync_FirstCallerCancels_OthersStillGetTheSharedLoad()
    {
        var load = BlockLoad();
        using var firstCaller = new CancellationTokenSource();
        using var secondCaller = new CancellationTokenSource();

        var first = _service.GetPageAsync(1, 10, firstCaller.Token).AsTask();
        var loadToken = await load.Started.Task.WaitAsync(Timeout);
        var second = _service.GetPageAsync(1, 10, secondCaller.Token).AsTask();

        await firstCaller.CancelAsync();
        await first.Invoking(t => t.WaitAsync(Timeout)).Should().ThrowAsync<OperationCanceledException>();

        loadToken.IsCancellationRequested.Should().BeFalse("the second caller is still waiting");
        _scopesEnded.Should().Be(0, "the load is still using its scope");

        load.Result.SetResult(([CreateQuote("Shared")], 1));

        (await second.WaitAsync(Timeout)).Items.Should().ContainSingle().Which.Text.Should().Be("Shared");
        await ReceivedLoads(1, 10, times: 1);
    }

    [Fact]
    public async Task GetPageAsync_EveryCallerCancels_CancelsTheLoad()
    {
        var load = BlockLoad();
        using var caller = new CancellationTokenSource();

        var call = _service.GetPageAsync(1, 10, caller.Token).AsTask();
        var loadToken = await load.Started.Task.WaitAsync(Timeout);
        var loadCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var registration = loadToken.Register(() => loadCancelled.TrySetResult());

        await caller.CancelAsync();

        await call.Invoking(t => t.WaitAsync(Timeout)).Should().ThrowAsync<OperationCanceledException>();
        await loadCancelled.Invoking(c => c.Task.WaitAsync(Timeout)).Should().NotThrowAsync();
        load.Result.SetCanceled(loadToken);
    }

    [Fact]
    public async Task GetPageAsync_LoadFails_ThrowsOriginalExceptionAndCachesNothing()
    {
        _repository.GetPagedAsync(1, 10, Arg.Any<CancellationToken>()).Returns(
            _ => throw new InvalidOperationException("Database down"),
            _ => Task.FromResult((new List<Quote> { CreateQuote("Recovered") }, 1)));

        await _service.Invoking(s => s.GetPageAsync(1, 10, CancellationToken.None).AsTask())
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("Database down");

        (await _service.GetPageAsync(1, 10, CancellationToken.None))
            .Items.Should().ContainSingle().Which.Text.Should().Be("Recovered");
    }

    [Fact]
    public async Task GetPageAsync_LoadRunsInTheTraceOfTheCaller()
    {
        ActivityTraceId? loadTrace = null;
        _repository.GetPagedAsync(1, 10, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            loadTrace = Activity.Current?.TraceId;
            return Task.FromResult((new List<Quote>(), 0));
        });
        // A cancellable token, as every request has.
        using var caller = new CancellationTokenSource();
        using var request = new Activity("request").Start();

        await _service.GetPageAsync(1, 10, caller.Token);

        loadTrace.Should().Be(request.TraceId);
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    public async Task GetPageAsync_InvalidPaging_ThrowsWithoutLoading(int page, int size)
    {
        await _service.Invoking(s => s.GetPageAsync(page, size, CancellationToken.None).AsTask())
            .Should().ThrowAsync<ArgumentOutOfRangeException>();

        await _repository.DidNotReceiveWithAnyArgs().GetPagedAsync(default, default, default);
    }

    private void Returns(int page, int size, Quote quote) =>
        _repository.GetPagedAsync(page, size, Arg.Any<CancellationToken>())
            .Returns((new List<Quote> { quote }, 1));

    private Task ReceivedLoads(int page, int size, int times) =>
        _repository.Received(times).GetPagedAsync(page, size, Arg.Any<CancellationToken>());

    // A load that reports the token it was given, then waits until the test completes it.
    private (TaskCompletionSource<CancellationToken> Started,
        TaskCompletionSource<(List<Quote>, int)> Result) BlockLoad()
    {
        var started = new TaskCompletionSource<CancellationToken>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var result = new TaskCompletionSource<(List<Quote>, int)>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        _repository.GetPagedAsync(1, 10, Arg.Any<CancellationToken>()).Returns(call =>
        {
            started.TrySetResult(call.Arg<CancellationToken>());
            return result.Task;
        });

        return (started, result);
    }

    private static Quote CreateQuote(string text) =>
        ((QuoteCreationResult.Success)Quote.Create(
            "Ada Lovelace", text, "internal:user-1",
            // Unspecified, as EF Core reads it from the database.
            new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Unspecified).AddTicks(1234567))).Value;

    // Disposed with its scope, like the DbContext.
    private sealed class ScopeProbe(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }
}
