using CrowdPulse.BuildingBlocks;

namespace CrowdPulse.Modules.Bookings.Domain;

/// <summary>
/// Aggregate root. Every status change goes through a method here, and repeated
/// messages have no further effect on the booking.
/// </summary>
public sealed class Booking : AggregateRoot
{
    private readonly List<BookingLine> _lines = [];

    private Booking() { }

    public Guid Id { get; private set; }
    public Guid EventId { get; private set; }
    public Customer Customer { get; private set; } = null!;
    public BookingStatus Status { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public Guid? PaymentId { get; private set; }

    /// <summary>Concurrency token: of two simultaneous transitions, only one is saved.</summary>
    public int Version { get; private set; }

    public IReadOnlyList<BookingLine> Lines => _lines;

    public int TicketCount => _lines.Sum(l => l.Quantity);

    public Money Total => new(_lines.Sum(l => l.Quantity * l.UnitPrice.Amount), _lines[0].UnitPrice.Currency);

    public static Booking Place(
        Guid id, Guid eventId, Customer customer, IReadOnlyCollection<BookingLine> lines, DateTimeOffset expiresAt)
    {
        if (lines.Count == 0)
        {
            throw new ArgumentException("A booking needs at least one ticket.", nameof(lines));
        }

        if (lines.Select(l => l.UnitPrice.Currency).Distinct().Count() > 1)
        {
            throw new ArgumentException("All tickets in a booking must use one currency.", nameof(lines));
        }

        var booking = new Booking
        {
            Id = id,
            EventId = eventId,
            Customer = customer,
            ExpiresAt = expiresAt,
            Status = BookingStatus.PendingPayment
        };

        booking._lines.AddRange(lines);
        booking.Raise(new BookingPlacedDomainEvent(booking));
        return booking;
    }

    /// <summary>
    /// The only route to Confirmed. Money that cannot confirm this booking
    /// (too late, or a second payment) is sent back.
    /// </summary>
    public void RecordPayment(Guid paymentId, DateTimeOffset paidAt)
    {
        if (PaymentId == paymentId)
        {
            return;
        }

        if (Status == BookingStatus.PendingPayment && paidAt < ExpiresAt)
        {
            PaymentId = paymentId;
            MoveTo(BookingStatus.Confirmed, new BookingConfirmedDomainEvent(this));
            return;
        }

        if (Status == BookingStatus.PendingPayment)
        {
            MoveTo(BookingStatus.Expired, new BookingExpiredDomainEvent(this));
        }

        Raise(new RefundRequiredDomainEvent(this, paymentId));
    }

    public void RecordPaymentFailure()
    {
        if (Status == BookingStatus.PendingPayment)
        {
            MoveTo(BookingStatus.PaymentFailed, new BookingPaymentFailedDomainEvent(this));
        }
    }

    public void Expire(DateTimeOffset now)
    {
        if (Status == BookingStatus.PendingPayment && now >= ExpiresAt)
        {
            MoveTo(BookingStatus.Expired, new BookingExpiredDomainEvent(this));
        }
    }

    public void Cancel(CancellationReason reason)
    {
        if (Status is not (BookingStatus.PendingPayment or BookingStatus.Confirmed))
        {
            return;
        }

        MoveTo(BookingStatus.Cancelled, new BookingCancelledDomainEvent(this, reason));

        if (PaymentId is { } paymentId)
        {
            Raise(new RefundRequiredDomainEvent(this, paymentId));
        }
    }

    private void MoveTo(BookingStatus status, IDomainEvent domainEvent)
    {
        Status = status;
        Version++;
        Raise(domainEvent);
    }
}
