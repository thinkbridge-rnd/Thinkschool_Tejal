using CrowdPulse.BuildingBlocks;

namespace CrowdPulse.Modules.Payments.Contracts;

public sealed record PaymentSucceeded(Guid PaymentId, Guid BookingId, DateTimeOffset PaidAt) : IntegrationEvent;

public sealed record PaymentFailed(Guid PaymentId, Guid BookingId, string Reason) : IntegrationEvent;

public sealed record RefundCompleted(Guid PaymentId, Guid BookingId) : IntegrationEvent;
