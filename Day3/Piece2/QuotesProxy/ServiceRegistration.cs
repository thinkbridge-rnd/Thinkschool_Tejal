using Azure.Core;
using Azure.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace QuotesProxy;

public static class ServiceRegistration
{
    public static IServiceCollection AddQuotesProxy(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddSingleton<IValidateOptions<ProxyOptions>, ProxyOptionsValidator>();
        services.AddOptions<ProxyOptions>()
            .Bind(configuration.GetSection(ProxyOptions.SectionName))
            .ValidateOnStart();

        // The Function App's own identity; there is no client secret. One instance, so its token
        // cache is shared by all requests.
        services.AddSingleton<TokenCredential>(
            _ => new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned));

        services.AddHttpClient<BackendClient>((provider, http) =>
            {
                var options = provider.GetRequiredService<IOptions<ProxyOptions>>().Value;

                http.BaseAddress = new Uri(options.BackendBaseUrl);
                // Long enough for the serverless database to wake up.
                http.Timeout = TimeSpan.FromSeconds(90);
                http.MaxResponseContentBufferSize = BackendClient.MaxResponseBytes;
            })
            // Never follow a redirect: it could carry a token or password to another address.
            // No cookies: handlers are shared between users.
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false
            })
            // The built-in HttpClient logging can include headers; BackendClient logs what is needed.
            .RemoveAllLoggers();

        return services;
    }
}
