using CrowdPulse.BuildingBlocks;
using CrowdPulse.Modules.Payments.Contracts;

namespace CrowdPulse.Modules.Bookings.Application;

public sealed class PaymentSucceededHandler(IBookingRepository bookings) : IIntegrationEventHandler<PaymentSucceeded>
{
    public async Task HandleAsync(PaymentSucceeded payment, CancellationToken cancellationToken)
    {
        var booking = await bookings.FindAsync(payment.BookingId, cancellationToken)
            ?? throw new InvalidOperationException($"Booking {payment.BookingId} was not found.");

        booking.RecordPayment(payment.PaymentId, payment.PaidAt);
        await bookings.SaveChangesAsync(cancellationToken);
    }
}
