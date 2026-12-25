using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace QuotesProxy.Functions;

// Both backend endpoints are anonymous and read only the body, so no token is ever forwarded.
// Angular does send the user's token with logout, but the backend revokes the refresh token in
// the body and ignores the header. Never log these bodies: they hold a password or refresh token.
public sealed class AuthFunctions(BackendClient backend)
{
    [Function("Login")]
    public Task<IActionResult> LoginAsync(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "auth/login")] HttpRequest request,
        CancellationToken ct) =>
        ForwardBodyAsync(request, "/api/auth/login", ct);

    [Function("Logout")]
    public Task<IActionResult> LogoutAsync(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "auth/logout")] HttpRequest request,
        CancellationToken ct) =>
        ForwardBodyAsync(request, "/api/auth/logout", ct);

    private async Task<IActionResult> ForwardBodyAsync(
        HttpRequest request, string path, CancellationToken ct)
    {
        var (body, error) = await ProxyRequest.ReadJsonBodyAsync(request, ct);

        return error ?? await backend.SendAnonymousAsync(HttpMethod.Post, path, body, ct);
    }
}
