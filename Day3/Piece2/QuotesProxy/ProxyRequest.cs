using System.Globalization;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace QuotesProxy;

// Checks incoming requests before anything is sent to the backend.
public static class ProxyRequest
{
    // The largest valid quote is about 7 KB, even with every character escaped.
    public const int MaxBodyBytes = 16 * 1024;

    // Exactly one "Bearer <token>" header; anything else counts as not signed in.
    public static AuthenticationHeaderValue? ReadUserToken(HttpRequest request)
    {
        var values = request.Headers.Authorization;

        return values.Count == 1 &&
               AuthenticationHeaderValue.TryParse(values[0], out var header) &&
               string.Equals(header.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase) &&
               !string.IsNullOrWhiteSpace(header.Parameter)
            ? header
            : null;
    }

    // Returns the body, or the error to send back. The body itself is not parsed or logged.
    public static async Task<(byte[] Body, IActionResult? Error)> ReadJsonBodyAsync(
        HttpRequest request, CancellationToken ct)
    {
        if (!request.HasJsonContentType())
        {
            return ([], ProxyResults.Problem(
                StatusCodes.Status415UnsupportedMediaType, "The request body must be JSON."));
        }

        var tooLarge = ProxyResults.Problem(
            StatusCodes.Status413PayloadTooLarge, "The request body is too large.");

        if (request.ContentLength > MaxBodyBytes)
            return ([], tooLarge);

        // Content-Length can be missing, so also count while reading. The extra byte detects overflow.
        var buffer = new byte[MaxBodyBytes + 1];
        var length = await request.Body.ReadAtLeastAsync(
            buffer, buffer.Length, throwOnEndOfStream: false, ct);

        return length > MaxBodyBytes ? ([], tooLarge) : (buffer[..length], null);
    }

    // Accepts only page and size, with the backend's own limits, and rebuilds the query from the
    // parsed numbers so no text from the caller reaches the backend URL.
    public static (string Query, IActionResult? Error) ReadPaging(HttpRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        var parts = new List<string>();

        foreach (var (key, values) in request.Query)
        {
            if (key.Equals("page", StringComparison.OrdinalIgnoreCase))
                Add("page", values, int.MaxValue, "Page must be at least 1.");
            else if (key.Equals("size", StringComparison.OrdinalIgnoreCase))
                Add("size", values, 100, "Size must be between 1 and 100.");
            else
                errors["query"] = ["Only page and size are allowed."];
        }

        return errors.Count > 0
            ? (string.Empty, ProxyResults.Problem(
                StatusCodes.Status400BadRequest, "One or more validation errors occurred.", errors))
            : (parts.Count > 0 ? "?" + string.Join('&', parts) : string.Empty, null);

        void Add(string name, Microsoft.Extensions.Primitives.StringValues values, int max, string message)
        {
            if (values.Count == 1 &&
                int.TryParse(values[0], NumberStyles.None, CultureInfo.InvariantCulture, out var number) &&
                number >= 1 && number <= max)
            {
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"{name}={number}"));
            }
            else
            {
                errors[name] = [message];
            }
        }
    }
}
