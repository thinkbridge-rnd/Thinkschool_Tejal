namespace CrowdPulse.Modules.Ticketing.Contracts;

/// <summary>
/// The only synchronous call between modules: a customer must learn immediately
/// whether tickets are available.
/// </summary>
public interface ITicketReservations
{
    /// <summary>Reserves every line or none. Repeating a booking ID does not reserve twice.</summary>
    Task<ReservationResult> ReserveAsync(ReserveTickets request, CancellationToken cancellationToken);
}

public sealed record ReserveTickets(Guid BookingId, Guid EventId, IReadOnlyList<TicketQuantity> Tickets);

public sealed record TicketQuantity(Guid TicketTypeId, int Quantity);

/// <summary><see cref="Tickets"/> is empty when the reservation was refused.</summary>
public sealed record ReservationResult(bool Reserved, IReadOnlyList<ReservedTicket> Tickets)
{
    public static ReservationResult Unavailable { get; } = new(false, []);
}

public sealed record ReservedTicket(Guid TicketTypeId, int Quantity, decimal UnitPrice, string Currency);
