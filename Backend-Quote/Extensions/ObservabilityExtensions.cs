using System.Diagnostics;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Piece2.Extensions;

public static class ObservabilityExtensions
{
    // Service name shown in the Aspire Dashboard and the name of the custom ActivitySource.
    public const string ServiceName = "Piece2";

    // Standard OpenTelemetry setting; also read by the OTLP exporter itself.
    private const string OtlpEndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";

    // Key Vault secret "AzureMonitor--ConnectionString" maps to the first key;
    // the second is the variable Azure (e.g. App Service) sets by convention.
    private const string AzureMonitorConnectionStringKey = "AzureMonitor:ConnectionString";
    private const string AppInsightsConnectionStringKey = "APPLICATIONINSIGHTS_CONNECTION_STRING";

    // One shared, long-lived source for custom business spans.
    // StartActivity returns null when nothing is listening, so callers must use ?.
    public static readonly ActivitySource ActivitySource = new(ServiceName);

    public static IServiceCollection AddObservability(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var otlpEndpoint = configuration[OtlpEndpointKey];

        // Blank counts as missing, so an empty AzureMonitor:ConnectionString still falls back.
        var azureMonitorConnectionString = configuration[AzureMonitorConnectionStringKey];

        if (string.IsNullOrWhiteSpace(azureMonitorConnectionString))
        {
            azureMonitorConnectionString = configuration[AppInsightsConnectionStringKey];
        }

        var openTelemetry = services.AddOpenTelemetry()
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

        // Adds the Azure Monitor exporter (traces, metrics, logs) to the same provider.
        // Only when configured: UseAzureMonitor throws at startup without a connection string.
        // The instrumentation above stays explicit: the distro does not register its own
        // ASP.NET Core / HttpClient instrumentation when the app references those packages.
        if (!string.IsNullOrWhiteSpace(azureMonitorConnectionString))
        {
            openTelemetry.UseAzureMonitor(options =>
                options.ConnectionString = azureMonitorConnectionString);
        }

        return services;
    }
}
