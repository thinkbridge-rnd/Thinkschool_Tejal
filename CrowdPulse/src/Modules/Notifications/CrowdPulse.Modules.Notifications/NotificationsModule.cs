using CrowdPulse.BuildingBlocks;
using CrowdPulse.Modules.Bookings.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace CrowdPulse.Modules.Notifications;

public static class NotificationsModule
{
    public static IServiceCollection AddNotificationsModule(this IServiceCollection services) =>
        services
            .AddSingleton<INotificationSender, LoggingNotificationSender>()
            .AddScoped<IIntegrationEventHandler<BookingClosed>, BookingClosedHandler>();
}
