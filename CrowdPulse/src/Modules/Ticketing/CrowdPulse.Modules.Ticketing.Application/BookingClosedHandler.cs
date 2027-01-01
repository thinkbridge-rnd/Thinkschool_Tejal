using CrowdPulse.BuildingBlocks;
using CrowdPulse.Modules.Bookings.Contracts;

namespace CrowdPulse.Modules.Ticketing.Application;

public sealed class BookingClosedHandler(ITicketInventoryStore store) : IIntegrationEventHandler<BookingClosed>
{
    public Task HandleAsync(BookingClosed booking, CancellationToken cancellationToken) =>
        store.ReleaseAsync(booking.BookingId, cancellationToken);
}
