using CrowdPulse.Modules.Ticketing.Application;
using CrowdPulse.Modules.Ticketing.Contracts;
using CrowdPulse.Modules.Ticketing.Domain;
using Microsoft.EntityFrameworkCore;

namespace CrowdPulse.Modules.Ticketing.Infrastructure;

internal sealed class TicketInventoryStore(TicketingDbContext db, TimeProvider clock) : ITicketInventoryStore
{
    public async Task<TicketHold?> TryHoldAsync(ReserveTickets request, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var existing = await db.Holds.AsNoTracking()
            .SingleOrDefaultAsync(h => h.BookingId == request.BookingId, cancellationToken);

        if (existing is not null)
        {
            return existing.Released ? null : existing;
        }

        var lines = new List<TicketHoldLine>();

        // A fixed order stops two multi-line bookings from deadlocking on a row-locking database.
        foreach (var ticket in request.Tickets.OrderBy(t => t.TicketTypeId))
        {
            // The availability check and the increment are one SQL statement, so no request can slip between them.
            var updated = await db.TicketTypes
                .Where(t => t.Id == ticket.TicketTypeId
                    && t.EventId == request.EventId
                    && t.OnSale
                    && t.Capacity - t.Reserved >= ticket.Quantity)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(t => t.Reserved, t => t.Reserved + ticket.Quantity), cancellationToken);

            if (updated == 0)
            {
                return null; // Disposing the transaction rolls back earlier lines.
            }

            var price = await db.TicketTypes
                .Where(t => t.Id == ticket.TicketTypeId)
                .Select(t => new { t.Price, t.Currency })
                .SingleAsync(cancellationToken);

            lines.Add(new TicketHoldLine(ticket.TicketTypeId, ticket.Quantity, price.Price, price.Currency));
        }

        var hold = new TicketHold(request.BookingId, lines, clock.GetUtcNow());
        db.Holds.Add(hold);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return hold;
    }

    public async Task ReleaseAsync(Guid bookingId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Only the first release changes the flag, so a repeated event cannot return capacity twice.
        var released = await db.Holds
            .Where(h => h.BookingId == bookingId && !h.Released)
            .ExecuteUpdateAsync(s => s.SetProperty(h => h.Released, true), cancellationToken);

        if (released == 0)
        {
            return;
        }

        var hold = await db.Holds.AsNoTracking().SingleAsync(h => h.BookingId == bookingId, cancellationToken);

        foreach (var line in hold.Lines.OrderBy(l => l.TicketTypeId))
        {
            await db.TicketTypes
                .Where(t => t.Id == line.TicketTypeId)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(t => t.Reserved, t => t.Reserved - line.Quantity), cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }
}
