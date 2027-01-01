using CrowdPulse.BuildingBlocks;
using CrowdPulse.Modules.Bookings.Contracts;

namespace CrowdPulse.Modules.Notifications;

internal sealed class BookingClosedHandler(INotificationSender sender) : IIntegrationEventHandler<BookingClosed>
{
    public Task HandleAsync(BookingClosed booking, CancellationToken cancellationToken)
    {
        var message = booking.Reason switch
        {
            BookingCloseReason.ReservationExpired => "Your reservation expired and the tickets were released.",
            BookingCloseReason.PaymentFailed => "Your payment failed and the tickets were released.",
            BookingCloseReason.EventCancelled => "The event was cancelled. Any payment will be refunded.",
            _ => "Your booking was cancelled."
        };

        return sender.SendAsync(booking.CustomerEmail, message, cancellationToken);
    }
}
