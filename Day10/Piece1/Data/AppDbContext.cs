using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging;
using Piece1.Models;

namespace Piece1.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(
        DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    public DbSet<Quote> Quotes => Set<Quote>();

    protected override void OnConfiguring(
        DbContextOptionsBuilder optionsBuilder)
    {
        if (!optionsBuilder.IsConfigured)
        {
            optionsBuilder.UseSqlite("Data Source=quotes.db");

            // Only the fallback logs SQL, so the benchmark's timings are not affected.
            ConfigureSqlLogging(optionsBuilder);
        }
    }

    private static void ConfigureSqlLogging(
        DbContextOptionsBuilder optionsBuilder)
    {
        var core = optionsBuilder.Options
            .FindExtension<CoreOptionsExtension>();

        // Keep any logging the caller has already set up.
        if (core?.DbContextLogger is null && core?.LoggerFactory is null)
        {
            optionsBuilder.LogTo(Console.WriteLine, LogLevel.Information);
        }

        // Shows real parameter values, so Development only.
        // If DOTNET_ENVIRONMENT is not set, treat it as Production.
        var environment =
            Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT");

        if (string.Equals(
            environment, "Development", StringComparison.OrdinalIgnoreCase))
        {
            optionsBuilder.EnableSensitiveDataLogging();
        }
    }
}