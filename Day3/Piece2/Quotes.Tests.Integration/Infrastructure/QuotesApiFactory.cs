using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Piece2.Data;
using Piece2.Migrations.SqlServer;
using Piece2.Services;

namespace Quotes.Tests.Integration.Infrastructure;

// One factory per test: its own app host, its own SQL Server database and its own clock.
// Only the DbContext and IClock are replaced; every other service and middleware is the real one.
public sealed class QuotesApiFactory(
    SqlServerContainerFixture sqlServer,
    Action<IServiceCollection>? configureTestServices = null)
    : WebApplicationFactory<Program>
{
    private int _databaseDropped;

    // A database name no other test uses, inside the shared SQL Server 2022 container.
    public string DatabaseName { get; } = $"quotes_{Guid.NewGuid():N}";

    // The running container's connection string, pointed at this test's own database.
    public string ConnectionString => new SqlConnectionStringBuilder(sqlServer.ServerConnectionString)
    {
        InitialCatalog = DatabaseName
    }.ConnectionString;

    // Starts at the real current time (to the second): JWT lifetime validation in the
    // JwtBearer handler uses the system clock, so issued tokens must be close to real time.
    public FakeClock Clock { get; } = new(
        DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // "Testing": the Development-only user seeding in Program.cs does not run.
        builder.UseEnvironment("Testing");

        // A random signing key per factory; no real secret is used or needed.
        builder.UseSetting(
            "Jwt:SecretKey", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));

        builder.ConfigureTestServices(services =>
        {
            // Remove the production registration (options and its UseSqlite("quotes.db") callback)...
            services.RemoveAll<DbContextOptions<QuotesDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<QuotesDbContext>>();

            // ...and use this test's SQL Server database with the SQL Server migrations.
            // Program.cs runs MigrateAsync at startup, which creates the database and applies
            // every migration before the host accepts its first request.
            services.AddDbContext<QuotesDbContext>(
                options => options.UseQuotesSqlServer(ConnectionString));

            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(Clock);

            // Optional per-test replacements (e.g. a dependency that fails on purpose).
            configureTestServices?.Invoke(services);
        });
    }

    // Creates the reader/creator/admin accounts (password "Test@12345") through the app's own seeder.
    public async Task SeedUsersAsync()
    {
        using var scope = Services.CreateScope();
        await DevelopmentUserSeeder.SeedAsync(
            scope.ServiceProvider.GetRequiredService<QuotesDbContext>());
    }

    // Runs an action against this factory's database (for arranging data and checking results).
    public async Task<T> WithDbAsync<T>(Func<QuotesDbContext, Task<T>> action)
    {
        using var scope = Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<QuotesDbContext>());
    }

    // Drops this test's database so nothing outlives the test. Runs once, and is a no-op
    // when the host never started (the database was never created).
    private async Task DropDatabaseAsync()
    {
        // Exactly once, even if Dispose and DisposeAsync race.
        if (Interlocked.Exchange(ref _databaseDropped, 1) == 1)
            return;

        var options = new DbContextOptionsBuilder<QuotesDbContext>();
        options.UseQuotesSqlServer(ConnectionString);

        await using var db = new QuotesDbContext(options.Options);
        await db.Database.EnsureDeletedAsync();
    }

    protected override void Dispose(bool disposing)
    {
        try
        {
            base.Dispose(disposing);
        }
        finally
        {
            // Still drop the database if stopping the host threw.
            if (disposing)
                DropDatabaseAsync().GetAwaiter().GetResult();
        }
    }

    // The drop runs first: the base DisposeAsync ends by calling Dispose(true), which then
    // finds the database already dropped instead of blocking on it. EnsureDeletedAsync
    // closes any connection the app still holds (SINGLE_USER WITH ROLLBACK IMMEDIATE).
    public override async ValueTask DisposeAsync()
    {
        await DropDatabaseAsync();
        await base.DisposeAsync();
    }
}
