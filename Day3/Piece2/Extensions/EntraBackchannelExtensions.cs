
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Logging;
using Polly;

namespace Piece2.Extensions;

public static class EntraBackchannelExtensions
{
    public const string HttpClientName = "EntraBackchannel";

    public static IServiceCollection AddEntraBackchannel(
        this IServiceCollection services,
        string scheme)
    {
        services
            .AddHttpClient(HttpClientName, client =>
            {
                client.MaxResponseContentBufferSize = 10 * 1024 * 1024;
            })
            .ConfigurePrimaryHttpMessageHandler(() =>
                new SocketsHttpHandler
                {
                    PooledConnectionLifetime = TimeSpan.FromMinutes(5)
                })
            .SetHandlerLifetime(Timeout.InfiniteTimeSpan)
            .AddStandardResilienceHandler()
            .Configure((options, serviceProvider) =>
            {
                var logger = serviceProvider
                    .GetRequiredService<ILoggerFactory>()
                    .CreateLogger("Piece2.Resilience.EntraBackchannel");

                // Bulkhead: outermost strategy. Excess calls are rejected, not queued.
                options.RateLimiter.DefaultRateLimiterOptions =
                    new ConcurrencyLimiterOptions
                    {
                        PermitLimit = 1000,
                        QueueLimit = 0
                    };

                options.RateLimiter.OnRejected = _ =>
                {
                    var limits = options.RateLimiter.DefaultRateLimiterOptions;

                    logger.LogWarning(
                        "Entra backchannel bulkhead REJECTED a request. " +
                        "Concurrency limit: {PermitLimit}, queue limit: {QueueLimit}",
                        limits.PermitLimit,
                        limits.QueueLimit);

                    return default;
                };

                options.TotalRequestTimeout.Timeout =
                    TimeSpan.FromSeconds(10);

                options.TotalRequestTimeout.OnTimeout = args =>
                {
                    logger.LogWarning(
                        "Entra backchannel TOTAL TIMEOUT: request abandoned after " +
                        "{TimeoutSeconds} s, including retries",
                        args.Timeout.TotalSeconds);

                    return default;
                };

                options.AttemptTimeout.Timeout =
                    TimeSpan.FromSeconds(3);

                options.AttemptTimeout.OnTimeout = args =>
                {
                    logger.LogWarning(
                        "Entra backchannel ATTEMPT TIMEOUT: attempt cancelled after " +
                        "{TimeoutSeconds} s",
                        args.Timeout.TotalSeconds);

                    return default;
                };

                options.Retry.MaxRetryAttempts = 3;
                options.Retry.BackoffType = DelayBackoffType.Exponential;
                options.Retry.UseJitter = true;
                options.Retry.Delay = TimeSpan.FromMilliseconds(500);
                // Repeating a POST, PUT, PATCH, DELETE or CONNECT could apply it twice.
                options.Retry.DisableForUnsafeHttpMethods();

                options.Retry.OnRetry = args =>
                {
                    logger.LogWarning(
                        args.Outcome.Exception,
                        "Entra backchannel retry {RetryNumber}. " +
                        "Delay: {DelayMs} ms. HTTP status: {StatusCode}",
                        args.AttemptNumber + 1,
                        args.RetryDelay.TotalMilliseconds,
                        args.Outcome.Result?.StatusCode);

                    return default;
                };

                options.CircuitBreaker.FailureRatio = 0.5;
                options.CircuitBreaker.SamplingDuration =
                    TimeSpan.FromSeconds(30);
                options.CircuitBreaker.MinimumThroughput = 4;
                options.CircuitBreaker.BreakDuration = TimeSpan.FromSeconds(5);

                options.CircuitBreaker.OnOpened = args =>
                {
                    logger.LogWarning(
                        args.Outcome.Exception,
                        "Entra backchannel circuit OPENED for {BreakSeconds} s. " +
                        "HTTP status: {StatusCode}",
                        args.BreakDuration.TotalSeconds,
                        args.Outcome.Result?.StatusCode);

                    return default;
                };

                options.CircuitBreaker.OnHalfOpened = _ =>
                {
                    logger.LogInformation(
                        "Entra backchannel circuit HALF-OPEN. Sending one probe request");

                    return default;
                };

                options.CircuitBreaker.OnClosed = _ =>
                {
                    logger.LogInformation(
                        "Entra backchannel circuit CLOSED. Normal traffic resumed");

                    return default;
                };
            });

        services
            .AddOptions<JwtBearerOptions>(scheme)
            .Configure<IHttpClientFactory>((options, factory) =>
            {
                options.Backchannel =
                    factory.CreateClient(HttpClientName);
            });

        return services;
    }
}
