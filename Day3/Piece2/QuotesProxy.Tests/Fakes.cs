using System.Net;
using System.Text;
using Azure.Core;
using Azure.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using QuotesProxy.Functions;

namespace QuotesProxy.Tests;

// One request as the backend would have received it.
public sealed record SentRequest(
    string Method, string Url, string? Authorization, string? ContentType, string? Body);

public sealed class FakeBackend : HttpMessageHandler
{
    public List<SentRequest> Requests { get; } = [];

    public Func<HttpResponseMessage> Respond { get; set; } = () => new(HttpStatusCode.OK);

    public void RespondWith(HttpStatusCode status, string? json = null) =>
        Respond = () => new HttpResponseMessage(status)
        {
            Content = json is null ? null : new StringContent(json, Encoding.UTF8, "application/json")
        };

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken ct)
    {
        Requests.Add(new SentRequest(
            request.Method.Method,
            request.RequestUri!.ToString(),
            request.Headers.Authorization?.ToString(),
            request.Content?.Headers.ContentType?.ToString(),
            request.Content is null ? null : await request.Content.ReadAsStringAsync(ct)));

        return Respond();
    }
}

public sealed class FakeCredential : TokenCredential
{
    public const string Token = "managed-identity-token";

    public List<string> Scopes { get; } = [];

    public bool Fails { get; set; }

    public override AccessToken GetToken(TokenRequestContext context, CancellationToken ct)
    {
        Scopes.AddRange(context.Scopes);

        return Fails
            ? throw new AuthenticationFailedException("identity failure with secret-detail")
            : new AccessToken(Token, DateTimeOffset.UtcNow.AddHours(1));
    }

    public override ValueTask<AccessToken> GetTokenAsync(
        TokenRequestContext context, CancellationToken ct) => new(GetToken(context, ct));
}

// Keeps everything that would be logged, including exceptions.
public sealed class RecordingLogger : ILogger<BackendClient>
{
    public List<string> Entries { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter) =>
        Entries.Add($"{formatter(state, exception)} {exception}");
}

// The real functions and BackendClient, with only the network and the identity replaced.
public sealed class ProxyHarness
{
    public const string BackendUrl = "https://backend.test";
    public const string Scope = "api://backend/.default";
    public const string UserToken = "user-token";

    public ProxyHarness()
    {
        var client = new BackendClient(
            new HttpClient(Backend) { BaseAddress = new Uri(BackendUrl) },
            Credential,
            Options.Create(new ProxyOptions { BackendBaseUrl = BackendUrl, BackendScope = Scope }),
            Logger);

        Quotes = new QuotesFunctions(client);
        Auth = new AuthFunctions(client);
    }

    public FakeBackend Backend { get; } = new();
    public FakeCredential Credential { get; } = new();
    public RecordingLogger Logger { get; } = new();
    public QuotesFunctions Quotes { get; }
    public AuthFunctions Auth { get; }

    public static HttpRequest Request(
        string? body = null,
        string? authorization = null,
        string query = "",
        string contentType = "application/json",
        bool sendLength = true)
    {
        var request = new DefaultHttpContext().Request;
        request.QueryString = new QueryString(query);

        if (authorization is not null)
            request.Headers.Authorization = authorization;

        if (body is not null)
        {
            var bytes = Encoding.UTF8.GetBytes(body);
            request.Body = new MemoryStream(bytes);
            request.ContentType = contentType;
            request.ContentLength = sendLength ? bytes.Length : null;
        }

        return request;
    }

    // Status and body of whatever result type a function returned.
    public static (int Status, string Body) Read(IActionResult result) => result switch
    {
        ContentResult content => (content.StatusCode!.Value, content.Content ?? string.Empty),
        StatusCodeResult status => (status.StatusCode, string.Empty),
        _ => throw new InvalidOperationException($"Unexpected result {result.GetType().Name}.")
    };
}
