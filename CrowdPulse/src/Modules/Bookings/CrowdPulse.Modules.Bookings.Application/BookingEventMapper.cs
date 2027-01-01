using CrowdPulse.BuildingBlocks;
using CrowdPulse.Modules.Bookings.Contracts;
using CrowdPulse.Modules.Bookings.Domain;

namespace CrowdPulse.Modules.Bookings.Application;

/// <summary>
/// Turns private domain events into public integration events. The planned outbox
/// will call this while saving the booking.
/// </summary>
public static class BookingEventMapper
{
    public static IntegrationEvent ToIntegrationEvent(IDomainEvent domainEvent) => domainEvent switch
    {
        BookingPlacedDomainEvent { Booking: var b } =>
            new BookingPlaced(b.Id, b.Total.Amount, b.Total.Currency, b.ExpiresAt),
        BookingConfirmedDomainEvent { Booking: var b } =>
            new BookingConfirmed(b.Id, b.EventId, b.Customer.Email, b.TicketCount),
        BookingExpiredDomainEvent { Booking: var b } => Closed(b, BookingCloseReason.ReservationExpired),
        BookingPaymentFailedDomainEvent { Booking: var b } => Closed(b, BookingCloseReason.PaymentFailed),
        BookingCancelledDomainEvent { Booking: var b, Reason: CancellationReason.Customer } =>
            Closed(b, BookingCloseReason.CancelledByCustomer),
        BookingCancelledDomainEvent { Booking: var b, Reason: CancellationReason.EventCancelled } =>
            Closed(b, BookingCloseReason.EventCancelled),
        RefundRequiredDomainEvent { Booking: var b, PaymentId: var paymentId } => new RefundRequested(b.Id, paymentId),
        _ => throw new ArgumentOutOfRangeException(nameof(domainEvent), domainEvent, "Unmapped domain event.")
    };

    private static BookingClosed Closed(Booking b, BookingCloseReason reason) =>
        new(b.Id, b.EventId, b.Customer.Email, reason);
}
