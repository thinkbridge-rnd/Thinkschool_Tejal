using CrowdPulse.Modules.Bookings.Infrastructure;
using CrowdPulse.Modules.Ticketing.Domain;
using CrowdPulse.Modules.Ticketing.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace CrowdPulse.IntegrationTests;

/// <summary>The real host on a temporary SQLite file, so parallel requests use separate connections.</summary>
public sealed class CrowdPulseApp : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _database = Path.Combine(Path.GetTempPath(), $"crowdpulse-{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseSetting("ConnectionStrings:CrowdPulse", $"Data Source={_database}");

    public async Task InitializeAsync()
    {
        await InScopeAsync(async services =>
        {
            await services.GetRequiredService<TicketingDbContext>().Database.EnsureCreatedAsync();

            // EnsureCreated does nothing once the file has tables, so the second module adds its own.
            await services.GetRequiredService<BookingsDbContext>()
                .GetService<IRelationalDatabaseCreator>().CreateTablesAsync();
        });
    }

    public async Task<T> InScopeAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    public Task InScopeAsync(Func<IServiceProvider, Task> action) =>
        InScopeAsync(async services =>
        {
            await action(services);
            return true;
        });

    public async Task<TicketType> AddTicketTypeAsync(Guid eventId, int capacity)
    {
        var type = new TicketType(Guid.NewGuid(), eventId, "General", 500, "INR", capacity);
        await InScopeAsync(async services =>
        {
            var db = services.GetRequiredService<TicketingDbContext>();
            db.TicketTypes.Add(type);
            await db.SaveChangesAsync();
        });
        return type;
    }

    public Task<int> ReservedAsync(Guid ticketTypeId) =>
        InScopeAsync(services => services.GetRequiredService<TicketingDbContext>().TicketTypes
            .Where(t => t.Id == ticketTypeId).Select(t => t.Reserved).SingleAsync());

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();
        File.Delete(_database);
    }
}
