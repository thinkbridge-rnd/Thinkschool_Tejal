namespace CrowdPulse.Modules.Bookings.Domain;

public enum BookingStatus
{
    PendingPayment,
    Confirmed,
    Expired,
    PaymentFailed,
    Cancelled
}

public enum CancellationReason
{
    Customer,
    EventCancelled
}
