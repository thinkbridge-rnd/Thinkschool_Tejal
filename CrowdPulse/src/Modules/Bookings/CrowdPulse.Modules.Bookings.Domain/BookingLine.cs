namespace CrowdPulse.Modules.Bookings.Domain;

/// <summary>Child entity: reachable only through its <see cref="Booking"/>.</summary>
public sealed class BookingLine
{
    private BookingLine() { }

    public BookingLine(Guid ticketTypeId, int quantity, Money unitPrice)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);

        TicketTypeId = ticketTypeId;
        Quantity = quantity;
        UnitPrice = unitPrice;
    }

    public Guid TicketTypeId { get; private set; }
    public int Quantity { get; private set; }
    public Money UnitPrice { get; private set; } = null!;
}
