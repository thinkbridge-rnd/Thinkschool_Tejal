using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace Piece2.Endpoints;

// Development-only endpoints that make a real outgoing HTTP call back into this app,
// so HttpClient tracing and trace-context propagation can be seen in the Aspire Dashboard.
public static class DiagnosticsEndpoints
{
    public const string HttpClientName = "Diagnostics.Self";
    public const string BaseAddressKey = "Diagnostics:SelfBaseAddress";

    private const string PingPath = "/api/diagnostics/ping";

    public static IEndpointRouteBuilder MapDiagnosticsEndpoints(
        this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/diagnostics");

        group.MapGet("/ping", () => Results.Ok(new PingResponse("pong")))
        .WithName("DiagnosticsPing")
        .WithSummary("Diagnostics ping")
        .WithDescription("Returns a fixed response. Target of the outbound self-call.")
        .Produces<PingResponse>(StatusCodes.Status200OK);

        group.MapGet("/outbound", async (
            IHttpClientFactory httpClientFactory,
            IServer server,
            CancellationToken ct) =>
        {
            var client = httpClientFactory.CreateClient(HttpClientName);

            if (client.BaseAddress is null)
            {
                return Results.Problem(
                    title: "Diagnostics base address is not configured",
                    detail: $"Set '{BaseAddressKey}' to an absolute URL this app listens on.",
                    statusCode: StatusCodes.Status500InternalServerError);
            }

            // Refuse to call an address this app is not listening on, e.g. https
            // when only http is bound, instead of failing or calling elsewhere.
            var listening = server.Features.Get<IServerAddressesFeature>()?.Addresses
                ?? [];

            if (!IsListeningOn(listening, client.BaseAddress))
            {
                return Results.Problem(
                    title: "Diagnostics base address does not match this app",
                    detail: $"'{BaseAddressKey}' is {client.BaseAddress}, " +
                            $"but this app listens on: {string.Join(", ", listening)}.",
                    statusCode: StatusCodes.Status500InternalServerError);
            }

            using var response = await client.GetAsync(PingPath, ct);

            return Results.Ok(new OutboundCallResponse(
                new Uri(client.BaseAddress, PingPath).ToString(),
                (int)response.StatusCode));
        })
        .WithName("DiagnosticsOutbound")
        .WithSummary("Diagnostics outbound HTTP call")
        .WithDescription("Calls the ping endpoint through IHttpClientFactory to produce an HttpClient span.")
        .Produces<OutboundCallResponse>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status500InternalServerError);

        return app;
    }

    // The target must be loopback and match a bound address's scheme and port.
    private static bool IsListeningOn(ICollection<string> addresses, Uri target)
    {
        if (!target.IsLoopback)
            return false;

        foreach (var address in addresses)
        {
            var bound = BindingAddress.Parse(address);

            if (string.Equals(bound.Scheme, target.Scheme, StringComparison.OrdinalIgnoreCase) &&
                bound.Port == target.Port)
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>Response of the diagnostics ping endpoint.</summary>
public sealed record PingResponse(string Status);

/// <summary>Result of the outbound diagnostics call.</summary>
public sealed record OutboundCallResponse(
    string Target,
    int StatusCode);
