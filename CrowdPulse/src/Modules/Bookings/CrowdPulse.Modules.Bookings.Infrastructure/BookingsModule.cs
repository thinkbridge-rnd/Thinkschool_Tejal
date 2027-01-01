using CrowdPulse.BuildingBlocks;
using CrowdPulse.Modules.Bookings.Application;
using CrowdPulse.Modules.Payments.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrowdPulse.Modules.Bookings.Infrastructure;

public static class BookingsModule
{
    public static IServiceCollection AddBookingsModule(this IServiceCollection services, string connectionString) =>
        services
            .AddDbContext<BookingsDbContext>(o => o.UseSqlite(connectionString))
            .AddScoped<IBookingRepository, BookingRepository>()
            .AddScoped<PlaceBookingHandler>()
            .AddScoped<IIntegrationEventHandler<PaymentSucceeded>, PaymentSucceededHandler>();
}
