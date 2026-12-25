using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace QuotesProxy.Functions;

// AuthorizationLevel.Anonymous only means "no Functions key": a key could not be kept secret in
// Angular. The backend decides who may do what.
public sealed class QuotesFunctions(BackendClient backend)
{
    private const string QuotesPath = "/api/quotes";

    // Uses the Function's Managed Identity. A user token in the request is ignored, not forwarded.
    [Function("GetQuotes")]
    public async Task<IActionResult> GetPageAsync(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "quotes")] HttpRequest request,
        CancellationToken ct)
    {
        var (query, error) = ProxyRequest.ReadPaging(request);

        return error ?? await backend.GetAsProxyAsync($"{QuotesPath}/protected{query}", ct);
    }

    // Public in the backend, so no token is sent.
    [Function("GetQuoteById")]
    public async Task<IActionResult> GetByIdAsync(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "quotes/{id}")] HttpRequest request,
        string id,
        CancellationToken ct)
    {
        // Like the backend, an id that is not a GUID is simply not found.
        if (!Guid.TryParse(id, out var quoteId))
            return new NotFoundResult();

        return await backend.SendAnonymousAsync(
            HttpMethod.Get, $"{QuotesPath}/{quoteId}", jsonBody: null, ct);
    }

    // Sent with the user's own token: the backend checks quotes.write and records the owner.
    [Function("CreateQuote")]
    public async Task<IActionResult> CreateAsync(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "quotes")] HttpRequest request,
        CancellationToken ct)
    {
        if (ProxyRequest.ReadUserToken(request) is not { } userToken)
            return new UnauthorizedResult();

        var (body, error) = await ProxyRequest.ReadJsonBodyAsync(request, ct);

        return error ?? await backend.SendAsUserAsync(
            HttpMethod.Post, QuotesPath, userToken, body, ct);
    }

    // Sent with the user's own token: the backend checks quotes.write and owner-or-admin.
    [Function("DeleteQuote")]
    public async Task<IActionResult> DeleteAsync(
        [HttpTrigger(AuthorizationLevel.Anonymous, "delete", Route = "quotes/{id}")] HttpRequest request,
        string id,
        CancellationToken ct)
    {
        if (!Guid.TryParse(id, out var quoteId))
            return new NotFoundResult();

        if (ProxyRequest.ReadUserToken(request) is not { } userToken)
            return new UnauthorizedResult();

        return await backend.SendAsUserAsync(
            HttpMethod.Delete, $"{QuotesPath}/{quoteId}", userToken, jsonBody: null, ct);
    }
}
