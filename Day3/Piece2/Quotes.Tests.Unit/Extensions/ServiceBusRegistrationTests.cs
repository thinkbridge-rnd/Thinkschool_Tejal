using Azure.Core;
using Azure.Identity;
using Azure.Messaging.ServiceBus;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Piece2.Configuration;
using Piece2.Extensions;
using Piece2.Messaging;
using Piece2.Outbox;

namespace Quotes.Tests.Unit.Extensions;

// When and how the app registers Service Bus. Nothing here signs in or opens a connection.
public class ServiceBusRegistrationTests
{
    private const string Namespace = "test-namespace.servicebus.windows.net";

    // ServiceBusClient can only be disposed asynchronously, so the provider must be too.
    private static ServiceProvider Build(
        string? fullyQualifiedNamespace,
        string? topicName = "quote-events",
        string? connectionString = null,
        string? batchSize = null) =>
        new ServiceCollection()
            .AddLogging()
            .AddInfrastructure(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ServiceBus:FullyQualifiedNamespace"] = fullyQualifiedNamespace,
                    ["ServiceBus:TopicName"] = topicName,
                    ["ServiceBus:ConnectionString"] = connectionString,
                    // A null value would be bound as 0 instead of keeping the default.
                    [batchSize is null ? "Unused" : "OutboxRelay:BatchSize"] = batchSize
                })
                .Build())
            .BuildServiceProvider(validateScopes: true);

    private static ServiceBusOptions GetOptions(IServiceProvider services) =>
        services.GetRequiredService<IOptions<ServiceBusOptions>>().Value;

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task AddInfrastructure_BlankNamespace_RegistersNothingForServiceBus(
        string? fullyQualifiedNamespace)
    {
        // Act
        await using var services = Build(fullyQualifiedNamespace);

        // Assert
        AssertDisabled(services);
        GetOptions(services).IsEnabled.Should().BeFalse("blank is valid and means disabled");
    }

    [Fact]
    public async Task AddInfrastructure_OnlyAConnectionString_IsIgnored()
    {
        // Act
        await using var services = Build(
            fullyQualifiedNamespace: null,
            connectionString: $"Endpoint=sb://{Namespace};SharedAccessKeyName=name;SharedAccessKey=test-key");

        // Assert: there is no way to turn Service Bus on with a key.
        AssertDisabled(services);
    }

    [Fact]
    public async Task AddInfrastructure_Namespace_RegistersClientThatSignsInWithDefaultAzureCredential()
    {
        // Arrange
        await using var services = Build(Namespace);

        // Act
        var client = services.GetRequiredService<ServiceBusClient>();

        // Assert
        client.FullyQualifiedNamespace.Should().Be(Namespace);
        services.GetRequiredService<TokenCredential>().Should().BeOfType<DefaultAzureCredential>()
            .And.BeSameAs(services.GetRequiredService<TokenCredential>());
        GetOptions(services).TopicName.Should().Be("quote-events");
    }

    [Fact]
    public async Task AddInfrastructure_Namespace_RegistersOneClientForPublisherAndConsumer()
    {
        // Arrange
        await using var services = Build(Namespace);
        await using var scope = services.CreateAsyncScope();

        // Act
        var client = services.GetRequiredService<ServiceBusClient>();

        // Assert
        services.GetServices<ServiceBusClient>().Should().ContainSingle();
        scope.ServiceProvider.GetRequiredService<ServiceBusClient>().Should().BeSameAs(client);
        scope.ServiceProvider.GetRequiredService<IQuoteEventPublisher>()
            .Should().BeOfType<QuoteEventPublisher>()
            .And.BeSameAs(services.GetRequiredService<IQuoteEventPublisher>());
        services.GetServices<IHostedService>().OfType<QuoteEventConsumer>().Should().ContainSingle();
    }

    [Fact]
    public async Task AddInfrastructure_Namespace_RegistersOneOutboxRelayWithDefaultSettings()
    {
        // Act
        await using var services = Build(Namespace);

        // Assert
        services.GetServices<IHostedService>().OfType<OutboxRelay>().Should().ContainSingle();
        var options = services.GetRequiredService<IOptions<OutboxRelayOptions>>().Value;
        options.PollingIntervalSeconds.Should().Be(5);
        options.BatchSize.Should().Be(20);
    }

    [Fact]
    public async Task AddInfrastructure_InvalidRelayBatchSize_FailsValidation()
    {
        // Arrange
        await using var services = Build(Namespace, batchSize: "0");

        // Act
        var act = () => services.GetRequiredService<IOptions<OutboxRelayOptions>>().Value;

        // Assert
        act.Should().Throw<OptionsValidationException>().WithMessage("*BatchSize*");
    }

    [Theory]
    [InlineData("test-namespace")]
    [InlineData("sb://test-namespace.servicebus.windows.net")]
    [InlineData("https://test-namespace.servicebus.windows.net:443/")]
    [InlineData("test-namespace.servicebus.windows.net/quote-events")]
    [InlineData("Endpoint=sb://test-namespace.servicebus.windows.net;SharedAccessKeyName=name;SharedAccessKey=test-key")]
    public async Task AddInfrastructure_InvalidNamespace_FailsValidationWithoutRevealingIt(
        string fullyQualifiedNamespace)
    {
        // Arrange
        await using var services = Build(fullyQualifiedNamespace);

        // Act
        var act = () => GetOptions(services);

        // Assert
        act.Should().Throw<OptionsValidationException>()
            .WithMessage("*ServiceBus:FullyQualifiedNamespace*")
            .Which.Message.Should().NotContain("test-key").And.NotContain(fullyQualifiedNamespace);
    }

    [Fact]
    public async Task AddInfrastructure_MissingTopicName_FailsValidation()
    {
        // Arrange
        await using var services = Build(Namespace, topicName: "");

        // Act
        var act = () => GetOptions(services);

        // Assert
        act.Should().Throw<OptionsValidationException>().WithMessage("*TopicName*");
    }

    private static void AssertDisabled(IServiceProvider services)
    {
        services.GetService<ServiceBusClient>().Should().BeNull();
        services.GetService<TokenCredential>().Should().BeNull();
        services.GetService<IQuoteEventPublisher>().Should().BeNull();
        services.GetServices<IHostedService>().Should().NotContain(s => s is QuoteEventConsumer || s is OutboxRelay);
    }
}
