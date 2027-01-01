using CrowdPulse.BuildingBlocks;

namespace CrowdPulse.Modules.Bookings.Contracts;

public sealed record BookingPlaced(
    Guid BookingId, decimal Amount, string Currency, DateTimeOffset ExpiresAt) : IntegrationEvent;

public sealed record BookingConfirmed(
    Guid BookingId, Guid EventId, string CustomerEmail, int TicketCount) : IntegrationEvent;

/// <summary>The booking no longer holds tickets, whatever the reason.</summary>
public sealed record BookingClosed(
    Guid BookingId, Guid EventId, string CustomerEmail, BookingCloseReason Reason) : IntegrationEvent;

public sealed record RefundRequested(Guid BookingId, Guid PaymentId) : IntegrationEvent;

public enum BookingCloseReason
{
    ReservationExpired,
    PaymentFailed,
    CancelledByCustomer,
    EventCancelled
}
