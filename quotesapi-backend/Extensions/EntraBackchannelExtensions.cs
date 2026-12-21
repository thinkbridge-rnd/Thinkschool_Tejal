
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

                options.TotalRequestTimeout.Timeout =
                    TimeSpan.FromSeconds(10);

                options.AttemptTimeout.Timeout =
                    TimeSpan.FromSeconds(3);

                options.Retry.MaxRetryAttempts = 3;
                options.Retry.BackoffType = DelayBackoffType.Exponential;
                options.Retry.UseJitter = true;
                options.Retry.Delay = TimeSpan.FromMilliseconds(500);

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
