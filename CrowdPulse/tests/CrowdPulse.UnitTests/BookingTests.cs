using CrowdPulse.Modules.Bookings.Application;
using CrowdPulse.Modules.Bookings.Contracts;
using CrowdPulse.Modules.Bookings.Domain;

namespace CrowdPulse.UnitTests;

public class BookingTests
{
    private static readonly DateTimeOffset ExpiresAt = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset InTime = ExpiresAt.AddSeconds(-1);
    private static readonly Guid PaymentId = Guid.NewGuid();

    [Fact]
    public void Place_WithoutTickets_IsRejected() =>
        Assert.Throws<ArgumentException>(() => Booking.Place(
            Guid.NewGuid(), Guid.NewGuid(), new Customer(Guid.NewGuid(), "a@example.com"), [], ExpiresAt));

    [Fact]
    public void Total_SumsAllLines() => Assert.Equal(new Money(1000, "INR"), NewBooking().Total);

    [Fact]
    public void PaymentInTime_ConfirmsBooking()
    {
        var booking = NewBooking();

        booking.RecordPayment(PaymentId, InTime);

        Assert.Equal(BookingStatus.Confirmed, booking.Status);
        Assert.IsType<BookingConfirmedDomainEvent>(Assert.Single(booking.DomainEvents));
    }

    [Fact]
    public void SamePaymentTwice_ConfirmsOnce()
    {
        var booking = NewBooking();

        booking.RecordPayment(PaymentId, InTime);
        booking.RecordPayment(PaymentId, InTime);

        Assert.Single(booking.DomainEvents);
    }

    [Fact]
    public void SecondPayment_IsRefunded_AndBookingStaysConfirmed()
    {
        var booking = NewBooking();
        var second = Guid.NewGuid();
        booking.RecordPayment(PaymentId, InTime);

        booking.RecordPayment(second, InTime);

        Assert.Equal(BookingStatus.Confirmed, booking.Status);
        Assert.Equal(PaymentId, booking.PaymentId);
        Assert.Equal(new RefundRequiredDomainEvent(booking, second), booking.DomainEvents[^1]);
    }

    [Fact]
    public void PaymentAtExpiry_ExpiresBooking_AndIsRefunded()
    {
        var booking = NewBooking();

        booking.RecordPayment(PaymentId, ExpiresAt);

        Assert.Equal(BookingStatus.Expired, booking.Status);
        Assert.Collection(booking.DomainEvents,
            e => Assert.IsType<BookingExpiredDomainEvent>(e),
            e => Assert.IsType<RefundRequiredDomainEvent>(e));
    }

    [Fact]
    public void Expire_BeforeExpiry_DoesNothing()
    {
        var booking = NewBooking();

        booking.Expire(InTime);

        Assert.Equal(BookingStatus.PendingPayment, booking.Status);
    }

    [Fact]
    public void Expire_DoesNotTouchConfirmedBooking()
    {
        var booking = NewBooking();
        booking.RecordPayment(PaymentId, InTime);

        booking.Expire(ExpiresAt);

        Assert.Equal(BookingStatus.Confirmed, booking.Status);
    }

    [Theory]
    [InlineData(BookingStatus.Expired)]
    [InlineData(BookingStatus.PaymentFailed)]
    [InlineData(BookingStatus.Cancelled)]
    public void ClosedBooking_CanNeverBeConfirmed(BookingStatus closed)
    {
        var booking = NewBooking();
        switch (closed)
        {
            case BookingStatus.Expired: booking.Expire(ExpiresAt); break;
            case BookingStatus.PaymentFailed: booking.RecordPaymentFailure(); break;
            case BookingStatus.Cancelled: booking.Cancel(CancellationReason.Customer); break;
        }

        booking.RecordPayment(PaymentId, InTime);

        Assert.Equal(closed, booking.Status);
        Assert.IsType<RefundRequiredDomainEvent>(booking.DomainEvents[^1]);
    }

    [Fact]
    public void CancellingConfirmedBooking_RequestsOneRefund()
    {
        var booking = NewBooking();
        booking.RecordPayment(PaymentId, InTime);

        booking.Cancel(CancellationReason.EventCancelled);
        booking.Cancel(CancellationReason.EventCancelled);

        Assert.Single(booking.DomainEvents.OfType<BookingCancelledDomainEvent>());
        Assert.Single(booking.DomainEvents.OfType<RefundRequiredDomainEvent>());
    }

    [Fact]
    public void EveryClosingDomainEvent_MapsToBookingClosed()
    {
        Assert.Equal(BookingCloseReason.ReservationExpired, CloseReason(b => b.Expire(ExpiresAt)));
        Assert.Equal(BookingCloseReason.PaymentFailed, CloseReason(b => b.RecordPaymentFailure()));
        Assert.Equal(BookingCloseReason.CancelledByCustomer, CloseReason(b => b.Cancel(CancellationReason.Customer)));
        Assert.Equal(BookingCloseReason.EventCancelled, CloseReason(b => b.Cancel(CancellationReason.EventCancelled)));
    }

    private static BookingCloseReason CloseReason(Action<Booking> close)
    {
        var booking = NewBooking();
        close(booking);
        return Assert.IsType<BookingClosed>(
            BookingEventMapper.ToIntegrationEvent(Assert.Single(booking.DomainEvents))).Reason;
    }

    private static Booking NewBooking()
    {
        var booking = Booking.Place(
            Guid.NewGuid(),
            Guid.NewGuid(),
            new Customer(Guid.NewGuid(), "a@example.com"),
            [
                new BookingLine(Guid.NewGuid(), 2, new Money(300, "INR")),
                new BookingLine(Guid.NewGuid(), 1, new Money(400, "INR"))
            ],
            ExpiresAt);
        booking.ClearDomainEvents();
        return booking;
    }
}
