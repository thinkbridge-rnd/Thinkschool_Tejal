namespace CrowdPulse.Modules.Ticketing.Domain;

/// <summary>Tickets set aside for one booking. The booking ID is the key, so a booking has at most one hold.</summary>
public sealed class TicketHold
{
    private readonly List<TicketHoldLine> _lines = [];

    private TicketHold() { }

    public TicketHold(Guid bookingId, IEnumerable<TicketHoldLine> lines, DateTimeOffset createdAt)
    {
        BookingId = bookingId;
        CreatedAt = createdAt;
        _lines.AddRange(lines);
    }

    public Guid BookingId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public bool Released { get; private set; }
    public IReadOnlyList<TicketHoldLine> Lines => _lines;
}

public sealed record TicketHoldLine(Guid TicketTypeId, int Quantity, decimal UnitPrice, string Currency);
