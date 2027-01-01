using CrowdPulse.Modules.Ticketing.Contracts;

namespace CrowdPulse.Modules.Ticketing.Application;

public sealed class TicketReservations(ITicketInventoryStore store) : ITicketReservations
{
    public async Task<ReservationResult> ReserveAsync(ReserveTickets request, CancellationToken cancellationToken)
    {
        // A negative quantity would otherwise add capacity.
        if (request.Tickets.Count == 0 || request.Tickets.Any(t => t.Quantity <= 0))
        {
            throw new ArgumentException("Every ticket quantity must be positive.", nameof(request));
        }

        if (request.Tickets.DistinctBy(t => t.TicketTypeId).Count() != request.Tickets.Count)
        {
            throw new ArgumentException("Each ticket type may appear only once.", nameof(request));
        }

        var hold = await store.TryHoldAsync(request, cancellationToken);

        return hold is null
            ? ReservationResult.Unavailable
            : new ReservationResult(true, hold.Lines
                .Select(l => new ReservedTicket(l.TicketTypeId, l.Quantity, l.UnitPrice, l.Currency))
                .ToList());
    }
}
