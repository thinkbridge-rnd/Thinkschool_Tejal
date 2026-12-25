using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Piece2.Models;

namespace Piece2.Data;

// The single place that configures QuotesDbContext for SQL Server. Used by the app, the
// design-time factory (dotnet ef) and the SQL Server integration tests, so all of them share
// the model the migrations were generated from.
public static class SqlServerQuotesDb
{
    // By name: that project references this one, so it cannot be referenced back. It is loaded
    // only to run migrations, and is not part of the published app.
    public const string MigrationsAssembly = "Piece2.Migrations.SqlServer";

    public static DbContextOptionsBuilder UseQuotesSqlServer(
        this DbContextOptionsBuilder options, string connectionString) =>
        options
            .UseSqlServer(connectionString, sql => sql
                .MigrationsAssembly(MigrationsAssembly)
                // Azure SQL drops connections now and then, and a paused database refuses the first ones.
                .EnableRetryOnFailure())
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

        // One account per email, also when two replicas seed at the same moment.
        // 256 characters because, again, nvarchar(max) cannot be indexed.
        modelBuilder.Entity<User>(user =>
        {
            user.Property(entity => entity.Email).HasMaxLength(256);
            user.HasIndex(entity => entity.Email).IsUnique();
        });
    }
}
