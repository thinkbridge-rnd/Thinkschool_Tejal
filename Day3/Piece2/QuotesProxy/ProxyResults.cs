using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace QuotesProxy;

// Errors created by the proxy itself, in the same problem+json shape the backend uses.
// Titles are fixed texts: never put exception messages or request values in them.
public static class ProxyResults
{
    public static IActionResult BadGateway() =>
        Problem(StatusCodes.Status502BadGateway, "The quotes service is unavailable.");

    public static IActionResult Problem(
        int status, string title, IReadOnlyDictionary<string, string[]>? errors = null) =>
        new ContentResult
        {
            StatusCode = status,
            ContentType = "application/problem+json",
            Content = errors is null
                ? JsonSerializer.Serialize(new { title, status })
                : JsonSerializer.Serialize(new { title, status, errors })
        };
}
