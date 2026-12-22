using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Piece2.Data;

namespace Piece2.Migrations.SqlServer;

// Used only by `dotnet ef migrations add ... --project Piece2.Migrations.SqlServer`.
// Generating a migration never opens a connection, so the connection string below is a
// placeholder with no credentials; pass a real one as an argument to run `dotnet ef database update`.
public sealed class DesignTimeQuotesDbContextFactory : IDesignTimeDbContextFactory<QuotesDbContext>
{
    public QuotesDbContext CreateDbContext(string[] args)
    {
        var connectionString = args.FirstOrDefault()
            ?? "Server=localhost;Database=Quotes;Integrated Security=true;TrustServerCertificate=true";

        var options = new DbContextOptionsBuilder<QuotesDbContext>();
        options.UseQuotesSqlServer(connectionString);

        return new QuotesDbContext(options.Options);
    }
}
