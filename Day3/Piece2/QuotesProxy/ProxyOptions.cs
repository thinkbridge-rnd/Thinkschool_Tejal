using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace QuotesProxy;

// Bound from the "Proxy" section (app settings Proxy__BackendBaseUrl and Proxy__BackendScope).
// Neither value is a secret.
public sealed class ProxyOptions
{
    public const string SectionName = "Proxy";

    // The only host this proxy ever calls, e.g. https://quotes-api.example.azurecontainerapps.io
    public string BackendBaseUrl { get; set; } = string.Empty;

    // What the Managed Identity asks a token for, e.g. api://<backend app id>/.default
    public string BackendScope { get; set; } = string.Empty;
}

// Runs at startup, so a missing or unsafe setting stops the app instead of failing requests.
public sealed partial class ProxyOptionsValidator : IValidateOptions<ProxyOptions>
{
    public ValidateOptionsResult Validate(string? name, ProxyOptions options)
    {
        var errors = new List<string>();

        if (!IsSafeBaseUrl(options.BackendBaseUrl))
        {
            errors.Add(
                "Proxy:BackendBaseUrl must be an https address with only a host and optional port " +
                "(http is allowed for localhost).");
        }

        if (!EntraScope().IsMatch(options.BackendScope))
            errors.Add("Proxy:BackendScope must look like api://<backend app id>/.default.");

        return errors.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(errors);
    }

    // The backend's Entra identifier, then /.default. The identifier is an Application ID URI
    // (api://name or https://host, each with an optional path) or a client ID (GUID).
    // A pattern instead of Uri.TryCreate, which on Linux accepts "/.default" as a file path.
    [GeneratedRegex(
        @"\A(?:(?:api|https)://[A-Za-z0-9][A-Za-z0-9._-]*(?:/[A-Za-z0-9][A-Za-z0-9._-]*)*" +
        @"|[0-9A-Fa-f]{8}(?:-[0-9A-Fa-f]{4}){3}-[0-9A-Fa-f]{12})/\.default\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex EntraScope();

    // Tokens and passwords go to this address, so plain http is refused except on this machine.
    private static bool IsSafeBaseUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)) &&
        uri.UserInfo.Length == 0 &&
        uri.PathAndQuery == "/" &&
        uri.Fragment.Length == 0;
}
