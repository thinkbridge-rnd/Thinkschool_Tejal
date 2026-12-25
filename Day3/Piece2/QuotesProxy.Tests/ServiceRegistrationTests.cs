using System.Reflection;
using Azure.Core;
using Azure.Identity;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using static QuotesProxy.Tests.ProxyHarness;

namespace QuotesProxy.Tests;

// The real service setup, without the fake HttpMessageHandler.
public sealed class ServiceRegistrationTests
{
    [Fact]
    public void Identity_IsTheManagedIdentity()
    {
        using var services = Build("https://quotes.example.com");

        services.GetRequiredService<TokenCredential>().Should().BeOfType<ManagedIdentityCredential>();
    }

    [Fact]
    public void MissingSettings_StopTheApp()
    {
        using var services = Build(backendUrl: null);

        var act = () => services.GetRequiredService<IStartupValidator>().Validate();

        act.Should().Throw<OptionsValidationException>();
    }

    // Uses a real HTTP server on this machine, because the setting under test is in the real handler.
    [Fact]
    public async Task RealHttpClient_DoesNotFollowRedirects()
    {
        var redirectTargetCalled = false;

        await using var backend = WebApplication.CreateSlimBuilder().Build();
        backend.Urls.Add("http://127.0.0.1:0");
        backend.MapPost("/api/auth/login", () => Results.Redirect("/elsewhere", preserveMethod: true));
        backend.MapPost("/elsewhere", () => redirectTargetCalled = true);
        await backend.StartAsync();

        using var services = Build(backend.Urls.Single());
        var client = services.GetRequiredService<BackendClient>();

        var result = await client.SendAnonymousAsync(
            HttpMethod.Post, "/api/auth/login", "{}"u8.ToArray(), default);

        Read(result).Status.Should().Be(502);
        redirectTargetCalled.Should().BeFalse();
    }

    // The proxy must never offer more than these routes.
    [Fact]
    public void OnlyTheExpectedRoutesExist()
    {
        var routes = typeof(BackendClient).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods())
            .Where(method => method.GetCustomAttribute<FunctionAttribute>() is not null)
            .Select(method => method.GetParameters()
                .Select(parameter => parameter.GetCustomAttribute<HttpTriggerAttribute>())
                .Single(trigger => trigger is not null)!)
            .Select(trigger => $"{string.Join(',', trigger.Methods!)} {trigger.Route}");

        routes.Should().BeEquivalentTo(
            "get quotes",
            "get quotes/{id}",
            "post quotes",
            "delete quotes/{id}",
            "post auth/login",
            "post auth/logout");
    }

    private static ServiceProvider Build(string? backendUrl) =>
        new ServiceCollection()
            .AddLogging()
            .AddQuotesProxy(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Proxy:BackendBaseUrl"] = backendUrl,
                    ["Proxy:BackendScope"] = Scope
                })
                .Build())
            .BuildServiceProvider();
}
