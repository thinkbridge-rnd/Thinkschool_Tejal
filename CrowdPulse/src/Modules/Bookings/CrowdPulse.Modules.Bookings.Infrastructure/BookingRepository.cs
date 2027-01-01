using CrowdPulse.Modules.Bookings.Application;
using CrowdPulse.Modules.Bookings.Domain;
using Microsoft.EntityFrameworkCore;

namespace CrowdPulse.Modules.Bookings.Infrastructure;

internal sealed class BookingRepository(BookingsDbContext db) : IBookingRepository
{
    public Task<Booking?> FindAsync(Guid bookingId, CancellationToken cancellationToken) =>
        db.Bookings.SingleOrDefaultAsync(b => b.Id == bookingId, cancellationToken);

    public void Add(Booking booking) => db.Bookings.Add(booking);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
