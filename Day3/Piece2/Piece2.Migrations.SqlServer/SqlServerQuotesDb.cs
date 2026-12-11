using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Piece2.Data;
using Piece2.Models;

namespace Piece2.Migrations.SqlServer;

// The single place that configures QuotesDbContext for SQL Server. Used by the design-time
// factory (dotnet ef) and by the SQL Server integration tests, so the model the migrations
// were generated from is exactly the model the tests run against.
public static class SqlServerQuotesDb
{
    public static readonly string MigrationsAssembly =
        typeof(SqlServerQuotesDb).Assembly.GetName().Name!;

    public static DbContextOptionsBuilder UseQuotesSqlServer(
        this DbContextOptionsBuilder options, string connectionString) =>
        options
            .UseSqlServer(connectionString, sql => sql.MigrationsAssembly(MigrationsAssembly))
            .ReplaceService<IModelCustomizer, SqlServerQuotesModelCustomizer>();
}

// SQL Server-only model adjustments, applied after QuotesDbContext.OnModelCreating.
// They live here (not in QuotesDbContext) so the SQLite model and its migrations stay unchanged.
public sealed class SqlServerQuotesModelCustomizer(ModelCustomizerDependencies dependencies)
    : RelationalModelCustomizer(dependencies)
{
    public override void Customize(ModelBuilder modelBuilder, DbContext context)
    {
        base.Customize(modelBuilder, context);

        // RefreshToken.Token has a unique index. SQL Server cannot index nvarchar(max),
        // so bound it to the stored value: a SHA-256 hash as 64 hex characters.
        modelBuilder.Entity<RefreshToken>()
            .Property(token => token.Token)
            .HasMaxLength(64);
    }
}
