using CrowdPulse.Modules.Ticketing.Contracts;
using CrowdPulse.Modules.Ticketing.Domain;

namespace CrowdPulse.Modules.Ticketing.Application;

public interface ITicketInventoryStore
{
    /// <summary>Atomic across all lines. Returns null when any line is unavailable.</summary>
    Task<TicketHold?> TryHoldAsync(ReserveTickets request, CancellationToken cancellationToken);

    /// <summary>Returns the tickets to sale. Safe to repeat.</summary>
    Task ReleaseAsync(Guid bookingId, CancellationToken cancellationToken);
}
