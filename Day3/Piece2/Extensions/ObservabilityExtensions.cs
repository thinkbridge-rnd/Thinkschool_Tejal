using System.Diagnostics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Piece2.Extensions;

public static class ObservabilityExtensions
{
    // Service name shown in the Aspire Dashboard and the name of the custom ActivitySource.
    public const string ServiceName = "Piece2";

    // Standard OpenTelemetry setting; also read by the OTLP exporter itself.
    private const string OtlpEndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";

    // One shared, long-lived source for custom business spans.
    // StartActivity returns null when nothing is listening, so callers must use ?.
    public static readonly ActivitySource ActivitySource = new(ServiceName);

    public static IServiceCollection AddObservability(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var otlpEndpoint = configuration[OtlpEndpointKey];

        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(ServiceName))
            .WithTracing(tracing =>
            {
                tracing
                    .AddSource(ServiceName)
                    .AddAspNetCoreInstrumentation()
                    .AddEntityFrameworkCoreInstrumentation()
                    .AddHttpClientInstrumentation();

                // Export only when a collector is configured, so tests and CI run without one.
                if (!string.IsNullOrWhiteSpace(otlpEndpoint))
                {
                    tracing.AddOtlpExporter();
                }
            });

        return services;
    }
}
