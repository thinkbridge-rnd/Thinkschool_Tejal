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
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString =
            configuration.GetConnectionString("Quotes")
            ?? "Data Source=quotes.db";

        services.AddDbContext<QuotesDbContext>(options =>
            options.UseSqlite(connectionString));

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
        return services;
    }

    public static async Task ApplyMigrationsAsync(
        this WebApplication app,
        CancellationToken ct)
    {
        using var scope = app.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<QuotesDbContext>();

        await db.Database.MigrateAsync(ct);
    }
}