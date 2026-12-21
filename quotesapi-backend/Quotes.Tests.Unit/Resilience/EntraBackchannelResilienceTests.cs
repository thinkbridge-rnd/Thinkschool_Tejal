using System.Collections.Concurrent;
using System.Net;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Piece2.Extensions;
using Xunit.Abstractions;

namespace Quotes.Tests.Unit.Resilience;

// Exercises the production Polly configuration from AddEntraBackchannel. Only the primary
// SocketsHttpHandler is replaced by a fake, so no network, Entra tenant or credentials are used.
public class EntraBackchannelResilienceTests
{
    private const string Scheme = "Entra";
    private const string RetryLogCategory = "Piece2.Resilience.EntraBackchannel";

    // Never contacted: the fake handler answers every request in memory.
    private static readonly Uri MetadataUri =
        new("https://login.microsoftonline.com/test-tenant/v2.0/.well-known/openid-configuration");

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

    private static ServiceProvider BuildServices(HttpMessageHandler fake, ILoggerProvider logs)
    {
        var services = new ServiceCollection();
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Debug).AddProvider(logs));

        // Production registration: retry, timeouts, circuit breaker, backchannel wiring.
        services.AddEntraBackchannel(Scheme);

        // Registered later, so it replaces only the primary handler; the resilience handler stays.
        services.AddHttpClient(EntraBackchannelExtensions.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => fake);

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

    private sealed record LogEntry(
        string Category, LogLevel Level, string Message, IReadOnlyDictionary<string, object?> Properties);

    // Records every log entry and echoes warnings and above to the test output.
    private sealed class CapturingLoggerProvider(ITestOutputHelper output) : ILoggerProvider
    {
        private readonly ConcurrentQueue<LogEntry> _entries = new();
        private readonly ITestOutputHelper _output = output;

        public IReadOnlyList<LogEntry> RetryEntries() =>
            _entries.Where(e => e.Category == RetryLogCategory).ToList();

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

                if (logLevel >= LogLevel.Warning)
                {
                    owner._output.WriteLine($"[{logLevel}] {category}: {message}");
                }
            }
        }
    }
}
