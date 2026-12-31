using Azure.Core;
using Azure.Identity;
using Azure.Messaging.ServiceBus;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Piece2.Caching;
using Piece2.Commands;
using Piece2.Configuration;
using Piece2.Data;
using Piece2.Messaging;
using Piece2.Outbox;
using Piece2.Queries;
using Piece2.Repositories;
using Piece2.Services;

namespace Piece2.Extensions;

public static class InfrastructureExtensions
{
    // "Sqlite" (default: local development and tests) or "SqlServer" (Azure SQL).
    public const string ProviderKey = "Database:Provider";

    // Default: true for SQLite, false for SQL Server, where the schema is applied from a reviewed
    // script and the app's identity has no permission to change it.
    public const string MigrateOnStartupKey = "Database:MigrateOnStartup";

    private static bool UsesSqlServer(IConfiguration configuration) =>
        configuration[ProviderKey]?.Trim().ToLowerInvariant() switch
        {
            null or "" or "sqlite" => false,
            "sqlserver" => true,
            var other => throw new InvalidOperationException(
                $"'{ProviderKey}' must be 'Sqlite' or 'SqlServer', not '{other}'.")
        };

    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString =
            configuration.GetConnectionString("Quotes")
            ?? "Data Source=quotes.db";

        var usesSqlServer = UsesSqlServer(configuration);

        services.AddDbContext<QuotesDbContext>(options =>
        {
            if (usesSqlServer)
                options.UseQuotesSqlServer(connectionString);
            else
                options.UseSqlite(connectionString);
        });

        // Bound from the configuration pipeline: appsettings.json < appsettings.{Environment}.json
        // < user secrets (Development) < environment variables. Checked at startup.
        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddScoped<IQuoteRepositories, QuoteRepositories>();
        services.AddScoped<ICollectionRepository, CollectionRepository>();
        // Write side (CQRS): scoped because it uses the scoped quote repository.
        services.AddScoped<CreateQuoteCommandHandler>();
        // Read side (CQRS): scoped because it uses the scoped DbContext.
        services.AddScoped<LatestQuotesQueryHandler>();
        services.AddQuotesCaching(configuration);
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<IJwtTokenService, JwtTokenService>();
        services.AddSingleton<IRefreshTokenService, RefreshTokenService>();
        services.AddSingleton<RefreshTokenRotation>();
        // One queue for the whole application: requests write to it, the worker reads from it.
        services.AddSingleton<IBackgroundTaskQueue, BackgroundTaskQueue>();
        services.AddHostedService<BackgroundTaskWorker>();
        // Message handlers: scoped because they use the scoped DbContext.
        services.AddScoped<IdempotentMessageProcessor>();
        services.AddScoped<AuditQuoteCreatedHandler>();
        services.AddScoped<NotificationQuoteCreatedHandler>();
        services.AddServiceBusIfConfigured(configuration);
        return services;
    }

    // Without a namespace no client, publisher, consumer or outbox relay is registered: local
    // development, tests and CI run without Service Bus, and outbox messages stay pending.
    private static void AddServiceBusIfConfigured(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var section = configuration.GetSection(ServiceBusOptions.SectionName);

        services.AddOptions<ServiceBusOptions>()
            .Bind(section)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        if (section.Get<ServiceBusOptions>() is not { IsEnabled: true })
            return;

        // Managed identity in Azure; developer sign-in (az login, Visual Studio) locally.
        services.AddSingleton<TokenCredential>(_ => new DefaultAzureCredential());
        // One client for the whole application: its senders and receivers share one connection,
        // which opens on first use.
        services.AddSingleton(provider => new ServiceBusClient(
            provider.GetRequiredService<IOptions<ServiceBusOptions>>().Value.FullyQualifiedNamespace,
            provider.GetRequiredService<TokenCredential>()));
        services.AddSingleton<IQuoteEventPublisher, QuoteEventPublisher>();
        services.AddHostedService<QuoteEventConsumer>();

        services.AddOptions<OutboxRelayOptions>()
            .Bind(configuration.GetSection(OutboxRelayOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddHostedService<OutboxRelay>();
    }

    public static async Task ApplyMigrationsAsync(
        this WebApplication app,
        CancellationToken ct)
    {
        var migrateOnStartup = app.Configuration.GetValue(
            MigrateOnStartupKey, defaultValue: !UsesSqlServer(app.Configuration));

        if (!migrateOnStartup)
            return;

        using var scope = app.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<QuotesDbContext>();

        await db.Database.MigrateAsync(ct);
    }
}