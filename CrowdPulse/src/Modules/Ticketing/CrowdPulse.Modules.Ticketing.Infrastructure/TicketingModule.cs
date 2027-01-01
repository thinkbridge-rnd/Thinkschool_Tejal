using CrowdPulse.BuildingBlocks;
using CrowdPulse.Modules.Bookings.Contracts;
using CrowdPulse.Modules.Ticketing.Application;
using CrowdPulse.Modules.Ticketing.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrowdPulse.Modules.Ticketing.Infrastructure;

public static class TicketingModule
{
    public static IServiceCollection AddTicketingModule(this IServiceCollection services, string connectionString) =>
        services
            .AddDbContext<TicketingDbContext>(o => o.UseSqlite(connectionString))
            .AddScoped<ITicketInventoryStore, TicketInventoryStore>()
            .AddScoped<ITicketReservations, TicketReservations>()
            .AddScoped<IIntegrationEventHandler<BookingClosed>, BookingClosedHandler>();
}
