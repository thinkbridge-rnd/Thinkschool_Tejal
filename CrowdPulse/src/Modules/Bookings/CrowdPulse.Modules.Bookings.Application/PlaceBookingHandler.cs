using CrowdPulse.Modules.Bookings.Domain;
using CrowdPulse.Modules.Ticketing.Contracts;

namespace CrowdPulse.Modules.Bookings.Application;

/// <summary>The client creates <paramref name="BookingId"/>, so a retried request is recognised.</summary>
public sealed record PlaceBooking(
    Guid BookingId, Guid EventId, Customer Customer, IReadOnlyList<TicketQuantity> Tickets);

public sealed class PlaceBookingHandler(
    ITicketReservations reservations, IBookingRepository bookings, TimeProvider clock)
{
    public static readonly TimeSpan ReservationWindow = TimeSpan.FromMinutes(10);

    /// <returns>The booking, or null when the tickets are not available.</returns>
    public async Task<Booking?> HandleAsync(PlaceBooking command, CancellationToken cancellationToken)
    {
        if (await bookings.FindAsync(command.BookingId, cancellationToken) is { } existing)
        {
            return existing;
        }

        var reservation = await reservations.ReserveAsync(
            new ReserveTickets(command.BookingId, command.EventId, command.Tickets), cancellationToken);

        if (!reservation.Reserved)
        {
            return null;
        }

        // Prices come from Ticketing, never from the client.
        var lines = reservation.Tickets
            .Select(t => new BookingLine(t.TicketTypeId, t.Quantity, new Money(t.UnitPrice, t.Currency)))
            .ToList();

        var booking = Booking.Place(
            command.BookingId, command.EventId, command.Customer, lines, clock.GetUtcNow() + ReservationWindow);

        // If this save fails, the ticket hold has no booking. The planned reconciliation job releases it.
        bookings.Add(booking);
        await bookings.SaveChangesAsync(cancellationToken);
        return booking;
    }
}
