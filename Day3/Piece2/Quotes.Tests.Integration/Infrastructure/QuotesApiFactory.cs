using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Piece2.Data;
using Piece2.Services;

namespace Quotes.Tests.Integration.Infrastructure;

// One factory per test: its own app host, its own in-memory SQLite database and its own clock.
// Only the DbContext and IClock are replaced; every other service and middleware is the real one.
public sealed class QuotesApiFactory(Action<IServiceCollection>? configureTestServices = null)
    : WebApplicationFactory<Program>
{
    // An in-memory SQLite database lives exactly as long as its connection stays open,
    // so the factory keeps one connection open for its whole lifetime and closes it on dispose.
    // Opened when the factory is created, before the app host starts.
    private readonly SqliteConnection _connection = OpenInMemoryConnection();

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

            // ...and use this factory's in-memory database instead.
            // Program.cs applies the EF Core migrations to it at startup.
            services.AddDbContext<QuotesDbContext>(options => options.UseSqlite(_connection));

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

    private static SqliteConnection OpenInMemoryConnection()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        return connection;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing)
            _connection.Dispose();
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _connection.DisposeAsync();
    }
}
