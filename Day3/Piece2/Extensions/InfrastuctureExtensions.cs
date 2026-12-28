using Microsoft.EntityFrameworkCore;
using Piece2.Commands;
using Piece2.Configuration;
using Piece2.Data;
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
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<IJwtTokenService, JwtTokenService>();
        services.AddSingleton<IRefreshTokenService, RefreshTokenService>();
        services.AddSingleton<RefreshTokenRotation>();
        // One queue for the whole application: requests write to it, the worker reads from it.
        services.AddSingleton<IBackgroundTaskQueue, BackgroundTaskQueue>();
        services.AddHostedService<BackgroundTaskWorker>();
        return services;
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