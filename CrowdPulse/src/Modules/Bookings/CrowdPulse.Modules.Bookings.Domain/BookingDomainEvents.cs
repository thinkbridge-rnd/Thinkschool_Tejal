using CrowdPulse.BuildingBlocks;

namespace CrowdPulse.Modules.Bookings.Domain;

public sealed record BookingPlacedDomainEvent(Booking Booking) : IDomainEvent;

public sealed record BookingConfirmedDomainEvent(Booking Booking) : IDomainEvent;

public sealed record BookingExpiredDomainEvent(Booking Booking) : IDomainEvent;

public sealed record BookingPaymentFailedDomainEvent(Booking Booking) : IDomainEvent;

public sealed record BookingCancelledDomainEvent(Booking Booking, CancellationReason Reason) : IDomainEvent;

public sealed record RefundRequiredDomainEvent(Booking Booking, Guid PaymentId) : IDomainEvent;
