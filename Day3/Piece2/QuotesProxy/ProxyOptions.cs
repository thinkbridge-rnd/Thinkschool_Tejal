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
public sealed class ProxyOptionsValidator : IValidateOptions<ProxyOptions>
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

        if (!options.BackendScope.EndsWith("/.default", StringComparison.Ordinal) ||
            !Uri.TryCreate(options.BackendScope, UriKind.Absolute, out _))
        {
            errors.Add("Proxy:BackendScope must look like api://<backend app id>/.default.");
        }

        return errors.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(errors);
    }

    // Tokens and passwords go to this address, so plain http is refused except on this machine.
    private static bool IsSafeBaseUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)) &&
        uri.UserInfo.Length == 0 &&
        uri.PathAndQuery == "/" &&
        uri.Fragment.Length == 0;
}
