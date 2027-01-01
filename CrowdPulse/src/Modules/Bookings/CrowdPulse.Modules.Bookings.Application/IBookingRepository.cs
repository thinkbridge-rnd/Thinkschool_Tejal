using CrowdPulse.Modules.Bookings.Domain;

namespace CrowdPulse.Modules.Bookings.Application;

public interface IBookingRepository
{
    Task<Booking?> FindAsync(Guid bookingId, CancellationToken cancellationToken);

    void Add(Booking booking);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}
