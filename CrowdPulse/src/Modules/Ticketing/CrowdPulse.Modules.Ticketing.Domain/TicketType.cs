namespace CrowdPulse.Modules.Ticketing.Domain;

/// <summary>
/// Sellable inventory for one event. Reserved is changed only by the inventory store's
/// conditional update, because a check in memory cannot prevent overselling.
/// </summary>
public sealed class TicketType
{
    private TicketType() { }

    public TicketType(Guid id, Guid eventId, string name, decimal price, string currency, int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(price);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);

        Id = id;
        EventId = eventId;
        Name = name;
        Price = price;
        Currency = currency;
        Capacity = capacity;
        OnSale = true;
    }

    public Guid Id { get; private set; }
    public Guid EventId { get; private set; }
    public string Name { get; private set; } = null!;
    public decimal Price { get; private set; }
    public string Currency { get; private set; } = null!;
    public int Capacity { get; private set; }
    public int Reserved { get; private set; }
    public bool OnSale { get; private set; }
}
