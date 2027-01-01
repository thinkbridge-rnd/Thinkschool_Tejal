using System.Collections.Concurrent;
using System.Net;
using System.Threading.RateLimiting;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Piece2.Extensions;
using Polly;
using Polly.CircuitBreaker;
using Polly.RateLimiting;
using Polly.Timeout;
using Xunit.Abstractions;

namespace Quotes.Tests.Unit.Resilience;

// Exercises the production Polly configuration from AddEntraBackchannel. Only the primary
// SocketsHttpHandler is replaced by a fake, so no network, Entra tenant or credentials are used.
public class EntraBackchannelResilienceTests
{
    private const string Scheme = "Entra";
    private const string ResilienceLogCategory = "Piece2.Resilience.EntraBackchannel";

    // Never contacted: the fake handler answers every request in memory.
    private static readonly Uri MetadataUri =
        new("https://login.microsoftonline.com/test-tenant/v2.0/.well-known/openid-configuration");

    private static readonly TimeSpan BreakDuration = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan TotalTimeout = TimeSpan.FromSeconds(10);

    // Real-time safety net so a broken test fails instead of hanging. For the same reason, tests
    // with a manual clock do not dispose their provider: if a request is still in flight, Polly's
    // disposal waits for it on that stopped clock, and the real failure is never reported.
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(10);

    private readonly ITestOutputHelper _output;

    public EntraBackchannelResilienceTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task TransientFailures_AreRetried_UntilSuccess()
    {
        // Arrange: 503, 503, then 200.
        var handler = new SequenceHandler(
            HttpStatusCode.ServiceUnavailable,
            HttpStatusCode.ServiceUnavailable,
            HttpStatusCode.OK);
        var logs = new CapturingLoggerProvider(_output);
        await using var provider = BuildServices(handler, logs);

        // Act
        using var response = await Backchannel(provider).GetAsync(MetadataUri);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        handler.Calls.Should().Be(3);

        var retries = logs.RetryEntries();
        retries.Select(e => e.Properties["RetryNumber"]).Should().Equal(1, 2);
        retries.Should().AllSatisfy(e =>
        {
            e.Level.Should().Be(LogLevel.Warning);
            e.Properties["StatusCode"].Should().Be(HttpStatusCode.ServiceUnavailable);
            ((double)e.Properties["DelayMs"]!).Should().BePositive();
        });
    }

    [Fact]
    public async Task PersistentFailure_IsReturnedToCaller_AfterThreeRetries()
    {
        // Arrange: every attempt fails.
        var handler = new SequenceHandler(HttpStatusCode.ServiceUnavailable);
        var logs = new CapturingLoggerProvider(_output);
        await using var provider = BuildServices(handler, logs);

        // Act
        using var response = await Backchannel(provider).GetAsync(MetadataUri);

        // Assert: 1 attempt + 3 retries, and the final failure is not swallowed.
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        handler.Calls.Should().Be(4);
        logs.RetryEntries().Select(e => e.Properties["RetryNumber"]).Should().Equal(1, 2, 3);
    }

    [Fact]
    public void ProductionConfiguration_HasExpectedValues()
    {
        using var provider = BuildServices(
            new SequenceHandler(HttpStatusCode.OK), new CapturingLoggerProvider(_output));

        var options = provider
            .GetRequiredService<IOptionsMonitor<HttpStandardResilienceOptions>>()
            .Get($"{EntraBackchannelExtensions.HttpClientName}-standard");

        options.Retry.MaxRetryAttempts.Should().Be(3);
        options.Retry.BackoffType.Should().Be(DelayBackoffType.Exponential);
        options.Retry.Delay.Should().Be(TimeSpan.FromMilliseconds(500));
        options.Retry.UseJitter.Should().BeTrue();
        options.CircuitBreaker.FailureRatio.Should().Be(0.5);
        options.CircuitBreaker.SamplingDuration.Should().Be(TimeSpan.FromSeconds(30));
        options.CircuitBreaker.MinimumThroughput.Should().Be(4);
        options.CircuitBreaker.BreakDuration.Should().Be(BreakDuration);
        options.AttemptTimeout.Timeout.Should().Be(AttemptTimeout);
        options.TotalRequestTimeout.Timeout.Should().Be(TotalTimeout);
        options.RateLimiter.DefaultRateLimiterOptions.PermitLimit.Should().Be(1000);
        options.RateLimiter.DefaultRateLimiterOptions.QueueLimit.Should().Be(0);
    }

    [Fact]
    public async Task Get_IsRetried_WithExponentialBackoff()
    {
        var clock = new ManualTimeProvider();
        var handler = new SequenceHandler(HttpStatusCode.ServiceUnavailable);
        var logs = new CapturingLoggerProvider(_output, clock);
        var provider = BuildServices(handler, logs, clock, WithoutJitter);

        var request = Backchannel(provider).GetAsync(MetadataUri);

        // Each retry happens only once its full delay has passed: 500, 1000, 2000 ms.
        foreach (var (delayMs, callsBefore) in new[] { (500, 1), (1000, 2), (2000, 3) })
        {
            var delay = TimeSpan.FromMilliseconds(delayMs);
            await clock.WaitForTimerAsync(delay);
            handler.Calls.Should().Be(callsBefore);
            clock.Advance(delay);
        }

        using var response = await request.WaitAsync(Guard);

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        handler.Calls.Should().Be(4);
        logs.RetryEntries().Select(e => e.Properties["DelayMs"]).Should().Equal(500d, 1000d, 2000d);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task UnsafeMethod_IsNotRetried(string method)
    {
        var handler = new SequenceHandler(HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK);
        var logs = new CapturingLoggerProvider(_output);
        var provider = BuildServices(handler, logs, new ManualTimeProvider());

        var status = await SendAsync(provider, handler, new HttpMethod(method));

        status.Should().Be(HttpStatusCode.ServiceUnavailable);
        handler.Calls.Should().Be(1);
        logs.RetryEntries().Should().BeEmpty();
    }

    [Fact]
    public async Task Circuit_Opens_FailsFast_ThenHalfOpens_AndClosesAfterSuccessfulProbe()
    {
        // Four failures, then the dependency recovers.
        var clock = new ManualTimeProvider();
        var handler = new SequenceHandler(
            HttpStatusCode.ServiceUnavailable,
            HttpStatusCode.ServiceUnavailable,
            HttpStatusCode.ServiceUnavailable,
            HttpStatusCode.ServiceUnavailable,
            HttpStatusCode.OK);
        var logs = new CapturingLoggerProvider(_output, clock);
        var provider = BuildServices(handler, logs, clock);

        // Closed -> Open on the fourth failure.
        await OpenCircuitAsync(provider, handler, logs);

        // Open: rejected without reaching the backend, right up to the end of the break.
        await AssertFailsFastAsync(provider, handler);
        clock.Advance(BreakDuration - TimeSpan.FromMilliseconds(1));
        await AssertFailsFastAsync(provider, handler);
        logs.CircuitStates().Should().Equal("OPENED");

        // Open -> Half-Open -> Closed: the first request after the break is the probe.
        clock.Advance(TimeSpan.FromMilliseconds(1));
        (await SendAsync(provider, handler, HttpMethod.Get)).Should().Be(HttpStatusCode.OK);
        handler.Calls.Should().Be(5);
        logs.CircuitStates().Should().Equal("OPENED", "HALF-OPEN", "CLOSED");

        // Closed: traffic flows again.
        (await SendAsync(provider, handler, HttpMethod.Get)).Should().Be(HttpStatusCode.OK);
        handler.Calls.Should().Be(6);
    }

    [Fact]
    public async Task Circuit_Reopens_WhenHalfOpenProbeFails()
    {
        var clock = new ManualTimeProvider();
        var handler = new SequenceHandler(HttpStatusCode.ServiceUnavailable);
        var logs = new CapturingLoggerProvider(_output, clock);
        var provider = BuildServices(handler, logs, clock);
        await OpenCircuitAsync(provider, handler, logs);

        clock.Advance(BreakDuration);
        (await SendAsync(provider, handler, HttpMethod.Post))
            .Should().Be(HttpStatusCode.ServiceUnavailable);

        // One failed probe is enough to reopen, and a full new break starts.
        handler.Calls.Should().Be(5);
        logs.CircuitStates().Should().Equal("OPENED", "HALF-OPEN", "OPENED");
        clock.Advance(BreakDuration - TimeSpan.FromMilliseconds(1));
        await AssertFailsFastAsync(provider, handler);
    }

    [Fact]
    public async Task AttemptTimeout_CancelsHangingRequest()
    {
        var clock = new ManualTimeProvider();
        var handler = new HangingHandler();
        var logs = new CapturingLoggerProvider(_output, clock);
        var provider = BuildServices(handler, logs, clock);

        // POST, so the timeout is not hidden by a retry.
        var request = Backchannel(provider).PostAsync(MetadataUri, content: null);

        await clock.WaitForTimerAsync(AttemptTimeout);
        clock.Advance(AttemptTimeout - TimeSpan.FromMilliseconds(1));
        handler.Cancelled.Should().Be(0);
        clock.Advance(TimeSpan.FromMilliseconds(1));

        var act = () => request.WaitAsync(Guard);
        (await act.Should().ThrowAsync<TimeoutRejectedException>())
            .Which.Timeout.Should().Be(AttemptTimeout);
        handler.Calls.Should().Be(1);
        handler.Cancelled.Should().Be(1);
        logs.Messages().Should().ContainSingle(m => m.Contains("ATTEMPT TIMEOUT"));
    }

    [Fact]
    public async Task TotalTimeout_StopsRequest_EvenWithRetriesRemaining()
    {
        var clock = new ManualTimeProvider();
        var handler = new HangingHandler();
        var logs = new CapturingLoggerProvider(_output, clock);
        var provider = BuildServices(handler, logs, clock, WithoutJitter);

        var request = Backchannel(provider).GetAsync(MetadataUri);

        // 3 s attempt + 0.5 s delay + 3 s attempt + 1 s delay = 7.5 s.
        foreach (var delayMs in new[] { 500, 1000 })
        {
            await clock.WaitForTimerAsync(AttemptTimeout);
            clock.Advance(AttemptTimeout);
            await clock.WaitForTimerAsync(TimeSpan.FromMilliseconds(delayMs));
            clock.Advance(TimeSpan.FromMilliseconds(delayMs));
        }

        // The third attempt is cut off 2.5 s in, when the 10 s total runs out.
        await clock.WaitForTimerAsync(AttemptTimeout);
        clock.Advance(TimeSpan.FromSeconds(2.5));

        var act = () => request.WaitAsync(Guard);
        (await act.Should().ThrowAsync<TimeoutRejectedException>())
            .Which.Timeout.Should().Be(TotalTimeout);
        clock.Elapsed.Should().Be(TotalTimeout);
        handler.Calls.Should().Be(3);
        handler.Cancelled.Should().Be(3);
        logs.Messages().Should().ContainSingle(m => m.Contains("TOTAL TIMEOUT"));
    }

    [Fact]
    public async Task Bulkhead_RejectsThirdConcurrentRequest_WhenLimitIsTwo()
    {
        // Isolated provider: only this test lowers the limit, production stays at 1,000.
        var handler = new HangingHandler();
        var logs = new CapturingLoggerProvider(_output);
        var provider = BuildServices(handler, logs, new ManualTimeProvider(), options =>
            options.RateLimiter.DefaultRateLimiterOptions = new ConcurrencyLimiterOptions
            {
                PermitLimit = 2,
                QueueLimit = 0
            });
        var client = Backchannel(provider);

        // Two requests occupy both permits.
        var first = client.GetAsync(MetadataUri);
        var second = client.GetAsync(MetadataUri);
        await WaitUntilAsync(() => handler.Calls == 2);

        var third = () => client.GetAsync(MetadataUri).WaitAsync(Guard);
        await third.Should().ThrowAsync<RateLimiterRejectedException>();
        handler.Calls.Should().Be(2);
        logs.Messages().Should().ContainSingle(m => m.Contains("bulkhead REJECTED"));
        _output.WriteLine($"Third concurrent request rejected; backend calls: {handler.Calls}");

        // Finishing the first two frees their permits.
        handler.Release();
        using var firstResponse = await first.WaitAsync(Guard);
        using var secondResponse = await second.WaitAsync(Guard);
        using var fourthResponse = await client.GetAsync(MetadataUri).WaitAsync(Guard);
        new[] { firstResponse, secondResponse, fourthResponse }
            .Should().AllSatisfy(r => r.StatusCode.Should().Be(HttpStatusCode.OK));
        handler.Calls.Should().Be(3);
        _output.WriteLine($"Request accepted after permits were released; backend calls: {handler.Calls}");
    }

    // Jitter randomises delays, so tests that assert exact delays switch it off.
    private static void WithoutJitter(HttpStandardResilienceOptions options) =>
        options.Retry.UseJitter = false;

    // POST is not retried, so every request is exactly one failure for the circuit breaker.
    private async Task OpenCircuitAsync(
        IServiceProvider provider, SequenceHandler handler, CapturingLoggerProvider logs)
    {
        for (var i = 1; i <= 4; i++)
        {
            logs.CircuitStates().Should().BeEmpty("the circuit stays closed below 4 requests");
            (await SendAsync(provider, handler, HttpMethod.Post))
                .Should().Be(HttpStatusCode.ServiceUnavailable);
        }

        handler.Calls.Should().Be(4);
        logs.CircuitStates().Should().Equal("OPENED");
    }

    private async Task AssertFailsFastAsync(IServiceProvider provider, SequenceHandler handler)
    {
        var callsBefore = handler.Calls;

        var act = () => SendAsync(provider, handler, HttpMethod.Get);

        await act.Should().ThrowAsync<BrokenCircuitException>();
        handler.Calls.Should().Be(callsBefore);
    }

    // Sends one request and writes what the caller observed to the test output.
    private async Task<HttpStatusCode> SendAsync(
        IServiceProvider provider, SequenceHandler handler, HttpMethod method)
    {
        try
        {
            using var request = new HttpRequestMessage(method, MetadataUri);
            using var response = await Backchannel(provider).SendAsync(request).WaitAsync(Guard);
            _output.WriteLine($"{method} -> {(int)response.StatusCode}; backend calls: {handler.Calls}");
            return response.StatusCode;
        }
        catch (BrokenCircuitException)
        {
            _output.WriteLine($"{method} -> BrokenCircuitException; backend calls: {handler.Calls}");
            throw;
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(Guard);
        while (!condition())
        {
            await Task.Delay(1, timeout.Token);
        }
    }

    private static ServiceProvider BuildServices(
        HttpMessageHandler fake,
        ILoggerProvider logs,
        TimeProvider? clock = null,
        Action<HttpStandardResilienceOptions>? overrides = null)
    {
        var services = new ServiceCollection();
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Debug).AddProvider(logs));

        // Production registration: retry, timeouts, circuit breaker, backchannel wiring.
        services.AddEntraBackchannel(Scheme);

        // Registered later, so it replaces only the primary handler; the resilience handler stays.
        services.AddHttpClient(EntraBackchannelExtensions.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => fake);

        // Polly takes its clock from DI, so tests can move time instead of sleeping.
        if (clock is not null)
        {
            services.AddSingleton(clock);
        }

        // Runs after the production configuration, for this provider only.
        if (overrides is not null)
        {
            services.ConfigureAll(overrides);
        }

        return services.BuildServiceProvider();
    }

    // The same HttpClient the Entra JwtBearer scheme uses to fetch metadata and signing keys.
    private static HttpClient Backchannel(IServiceProvider provider) =>
        provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(Scheme).Backchannel;

    // Returns the given status codes in order; the last one repeats.
    private sealed class SequenceHandler(params HttpStatusCode[] statuses) : HttpMessageHandler
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var call = Interlocked.Increment(ref _calls);
            var status = statuses[Math.Min(call, statuses.Length) - 1];

            return Task.FromResult(new HttpResponseMessage(status)
            {
                RequestMessage = request,
                Content = new StringContent(status == HttpStatusCode.OK ? "{}" : "")
            });
        }
    }

    // Never answers until released; counts the attempts that were cancelled.
    private sealed class HangingHandler : HttpMessageHandler
    {
        private readonly TaskCompletionSource _release =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _calls;
        private int _cancelled;

        public int Calls => Volatile.Read(ref _calls);
        public int Cancelled => Volatile.Read(ref _cancelled);

        public void Release() => _release.SetResult();

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);

            try
            {
                await _release.Task.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Interlocked.Increment(ref _cancelled);
                throw;
            }

            return new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request };
        }
    }

    // A clock that moves only when Advance is called.
    private sealed class ManualTimeProvider : TimeProvider
    {
        private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        private readonly Lock _lock = new();
        private readonly List<ManualTimer> _timers = [];
        private TimeSpan _elapsed;

        public TimeSpan Elapsed
        {
            get { lock (_lock) { return _elapsed; } }
        }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Elapsed.Ticks;

        public override DateTimeOffset GetUtcNow() => Start + Elapsed;

        public override ITimer CreateTimer(
            TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, () => callback(state));
            timer.Change(dueTime, period);
            return timer;
        }

        // Waits until the pipeline has scheduled a timer that is due in exactly this long.
        public Task WaitForTimerAsync(TimeSpan dueIn) => WaitUntilAsync(() =>
        {
            lock (_lock)
            {
                return _timers.Any(t => t.DueAt == _elapsed + dueIn);
            }
        });

        public void Advance(TimeSpan by)
        {
            List<ManualTimer> due;

            lock (_lock)
            {
                _elapsed += by;
                due = _timers.Where(t => t.DueAt <= _elapsed).OrderBy(t => t.DueAt).ToList();
                _timers.RemoveAll(due.Contains);
            }

            due.ForEach(t => t.Fire());
        }

        // One-shot only: Polly does not use periodic timers.
        private sealed class ManualTimer(ManualTimeProvider owner, Action fire) : ITimer
        {
            public TimeSpan DueAt { get; private set; }

            public void Fire() => fire();

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (owner._lock)
                {
                    owner._timers.Remove(this);

                    if (dueTime != Timeout.InfiniteTimeSpan)
                    {
                        DueAt = owner._elapsed + dueTime;
                        owner._timers.Add(this);
                    }
                }

                return true;
            }

            public void Dispose()
            {
                lock (owner._lock)
                {
                    owner._timers.Remove(this);
                }
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    private sealed record LogEntry(
        string Category, LogLevel Level, string Message, IReadOnlyDictionary<string, object?> Properties);

    // Records every log entry. Echoes the pipeline's own entries, and any other warnings and
    // above, to the test output. With a manual clock, each line shows the simulated time.
    private sealed class CapturingLoggerProvider(
        ITestOutputHelper output, ManualTimeProvider? clock = null) : ILoggerProvider
    {
        private readonly ConcurrentQueue<LogEntry> _entries = new();
        private readonly ITestOutputHelper _output = output;
        private readonly ManualTimeProvider? _clock = clock;

        public IReadOnlyList<LogEntry> RetryEntries() =>
            ResilienceEntries().Where(e => e.Properties.ContainsKey("RetryNumber")).ToList();

        public IReadOnlyList<string> Messages() =>
            ResilienceEntries().Select(e => e.Message).ToList();

        // The circuit transitions in order, e.g. OPENED, HALF-OPEN, CLOSED.
        public IReadOnlyList<string> CircuitStates() =>
            Messages()
                .Where(m => m.StartsWith("Entra backchannel circuit "))
                .Select(m => m.Split(' ')[3].TrimEnd('.'))
                .ToList();

        private IEnumerable<LogEntry> ResilienceEntries() =>
            _entries.Where(e => e.Category == ResilienceLogCategory);

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, this);

        public void Dispose() { }

        private sealed class CapturingLogger(string category, CapturingLoggerProvider owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
                Exception? exception, Func<TState, Exception?, string> formatter)
            {
                var properties = (state as IEnumerable<KeyValuePair<string, object?>>)?
                    .ToDictionary(p => p.Key, p => p.Value) ?? [];
                var message = formatter(state, exception);

                owner._entries.Enqueue(new LogEntry(category, logLevel, message, properties));

                if (logLevel >= LogLevel.Warning || category == ResilienceLogCategory)
                {
                    var time = owner._clock is null ? "" : $"T+{owner._clock.Elapsed.TotalSeconds:0.000}s ";
                    owner._output.WriteLine($"{time}[{logLevel}] {category}: {message}");
                }
            }
        }
    }
}
