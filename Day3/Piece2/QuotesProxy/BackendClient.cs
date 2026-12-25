using System.Net.Http.Headers;
using Azure.Core;
using Azure.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace QuotesProxy;

// Sends one request to the Quotes API and turns the answer into the proxy's response.
// Each method states whose token is sent, so a token can only go where it is meant to.
// Nothing is retried here: a repeated POST could create a duplicate, and Angular already
// retries GET requests.
public sealed class BackendClient(
    HttpClient http,
    TokenCredential credential,
    IOptions<ProxyOptions> options,
    ILogger<BackendClient> logger)
{
    public const int MaxResponseBytes = 2 * 1024 * 1024;

    // No token at all: login, logout and the public single quote.
    public Task<IActionResult> SendAnonymousAsync(
        HttpMethod method, string path, byte[]? jsonBody, CancellationToken ct) =>
        SendAsync(method, path, authorization: null, jsonBody, isProxyIdentity: false, ct);

    // The signed-in user's own token, so the backend applies that user's permissions and ownership.
    public Task<IActionResult> SendAsUserAsync(
        HttpMethod method, string path, AuthenticationHeaderValue userToken, byte[]? jsonBody,
        CancellationToken ct) =>
        SendAsync(method, path, userToken, jsonBody, isProxyIdentity: false, ct);

    // The Function's Managed Identity. Read-only by design: the backend gives it quotes.read only.
    public async Task<IActionResult> GetAsProxyAsync(string path, CancellationToken ct)
    {
        AccessToken token;

        try
        {
            token = await credential.GetTokenAsync(
                new TokenRequestContext([options.Value.BackendScope]), ct);
        }
        catch (AuthenticationFailedException ex)
        {
            // Only the type: identity error messages can contain response details.
            logger.LogError(
                "Could not get a Managed Identity token ({ErrorType})", ex.GetType().Name);

            return ProxyResults.BadGateway();
        }

        return await SendAsync(
            HttpMethod.Get, path, new AuthenticationHeaderValue("Bearer", token.Token),
            jsonBody: null, isProxyIdentity: true, ct);
    }

    private async Task<IActionResult> SendAsync(
        HttpMethod method,
        string path,
        AuthenticationHeaderValue? authorization,
        byte[]? jsonBody,
        bool isProxyIdentity,
        CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = authorization;

        if (jsonBody is not null)
        {
            request.Content = new ByteArrayContent(jsonBody);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }

        try
        {
            using var response = await http.SendAsync(request, ct);
            var status = (int)response.StatusCode;

            // The caller did nothing wrong here, and a 401 would make Angular log the user out.
            if (isProxyIdentity && status is
                StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden)
            {
                logger.LogError(
                    "The backend refused the proxy's Managed Identity with status {StatusCode}", status);

                return ProxyResults.BadGateway();
            }

            if (status is >= 300 and < 400)
            {
                logger.LogError("The backend answered with an unexpected redirect {StatusCode}", status);

                return ProxyResults.BadGateway();
            }

            var body = await response.Content.ReadAsStringAsync(ct);

            // Only the status, content type and body are passed on, never other backend headers.
            return body.Length == 0
                ? new StatusCodeResult(status)
                : new ContentResult
                {
                    StatusCode = status,
                    ContentType = response.Content.Headers.ContentType?.ToString(),
                    Content = body
                };
        }
        catch (HttpRequestException ex)
        {
            logger.LogError("The backend could not be reached ({Error})", ex.HttpRequestError);

            return ProxyResults.BadGateway();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            logger.LogError("The backend did not answer in time");

            return ProxyResults.Problem(
                StatusCodes.Status504GatewayTimeout, "The quotes service took too long to respond.");
        }
    }
}
