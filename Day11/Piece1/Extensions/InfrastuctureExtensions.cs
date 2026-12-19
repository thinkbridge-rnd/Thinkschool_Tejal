using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Repositories;

namespace QuotesApi.Extensions;

public static class InfrastructureExtensions
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        string contentRootPath)
    {
        // Performance Day copy: uses its own perf.db, never the Week-1 quotes.db.
        var csb = new SqliteConnectionStringBuilder(
            configuration.GetConnectionString("Perf")
            ?? "Data Source=perf.db");

        // Anchor a relative file path to the project's content root so the
        // database always lives inside Day11/Piece1, whatever the CWD.
        if (!Path.IsPathRooted(csb.DataSource))
            csb.DataSource = Path.GetFullPath(
                Path.Combine(contentRootPath, csb.DataSource));

        var connectionString = csb.ToString();

        services.AddDbContext<QuotesDbContext>(options =>
            options.UseSqlite(connectionString));

        services.AddScoped<IQuoteRepositories, QuoteRepositories>();
        services.AddScoped<IAuthorRepositories, AuthorRepositories>();
        services.AddScoped<IAuthorDapperRepositories, AuthorDapperRepositories>();

        return services;
    }

    public static async Task ApplyMigrationsAsync(
        this WebApplication app)
    {
        using var scope = app.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<QuotesDbContext>();

        await db.Database.MigrateAsync();

        var logger = scope.ServiceProvider
            .GetRequiredService<ILoggerFactory>()
            .CreateLogger("QuotesSeeder");

        await QuotesSeeder.SeedAsync(db, logger);
    }
}