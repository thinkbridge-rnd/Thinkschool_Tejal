using Azure.Identity;

namespace Piece2.Extensions;

public static class KeyVaultExtensions
{
    public const string VaultUriKey = "KeyVault:VaultUri";

    // Adds Azure Key Vault as a configuration source when KeyVault:VaultUri is set.
    // Secret names map to keys with "--" as the separator, e.g. AzureMonitor--ConnectionString.
    public static IConfigurationBuilder AddKeyVaultIfConfigured(
        this IConfigurationBuilder builder)
    {
        // WebApplicationBuilder.Configuration is a ConfigurationManager, which can be read
        // directly; any other builder is built once to read the setting.
        var configuration = builder as IConfiguration ?? builder.Build();
        var vaultUri = configuration[VaultUriKey];

        // Not configured: local development, tests and CI run without Key Vault.
        if (string.IsNullOrWhiteSpace(vaultUri))
            return builder;

        // Configured but wrong: fail at startup instead of silently running without secrets.
        if (!Uri.TryCreate(vaultUri, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException(
                $"'{VaultUriKey}' must be an absolute https URI, e.g. https://<vault-name>.vault.azure.net/.");
        }

        // Managed identity in Azure; developer sign-in (az login, Visual Studio) locally.
        return builder.AddAzureKeyVault(uri, new DefaultAzureCredential());
    }
}
