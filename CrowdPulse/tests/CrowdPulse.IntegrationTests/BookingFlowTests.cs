using System.Net;
using CrowdPulse.BuildingBlocks;
using CrowdPulse.Modules.Bookings.Application;
using CrowdPulse.Modules.Bookings.Contracts;
using CrowdPulse.Modules.Bookings.Domain;
using CrowdPulse.Modules.Payments.Contracts;
using CrowdPulse.Modules.Ticketing.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace CrowdPulse.IntegrationTests;

public class BookingFlowTests(CrowdPulseApp app) : IClassFixture<CrowdPulseApp>
{
    private readonly Guid _eventId = Guid.NewGuid();

    [Fact]
    public async Task Host_StartsWithAllModules()
    {
        var response = await app.CreateClient().GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task FiftyParallelBookings_ForTenTickets_SellExactlyTen()
    {
        var type = await app.AddTicketTypeAsync(_eventId, capacity: 10);

        var bookings = await Task.WhenAll(Enumerable.Range(0, 50)
            .Select(_ => Task.Run(() => PlaceAsync(Guid.NewGuid(), new TicketQuantity(type.Id, 1)))));

        Assert.Equal(10, bookings.Count(b => b is not null));
        Assert.Equal(10, await app.ReservedAsync(type.Id));
    }

    [Fact]
    public async Task WhenOneTicketTypeIsSoldOut_NothingIsReserved()
    {
        var available = await app.AddTicketTypeAsync(_eventId, capacity: 10);
        var tooSmall = await app.AddTicketTypeAsync(_eventId, capacity: 1);

        var booking = await PlaceAsync(
            Guid.NewGuid(), new TicketQuantity(available.Id, 2), new TicketQuantity(tooSmall.Id, 2));

        Assert.Null(booking);
        Assert.Equal(0, await app.ReservedAsync(available.Id));
        Assert.Equal(0, await app.ReservedAsync(tooSmall.Id));
    }

    [Fact]
    public async Task RetriedRequest_ReservesOnce()
    {
        var type = await app.AddTicketTypeAsync(_eventId, capacity: 10);
        var bookingId = Guid.NewGuid();

        await PlaceAsync(bookingId, new TicketQuantity(type.Id, 2));
        var retry = await PlaceAsync(bookingId, new TicketQuantity(type.Id, 2));

        Assert.Equal(bookingId, retry?.Id);
        Assert.Equal(2, await app.ReservedAsync(type.Id));
    }

    [Fact]
    public async Task PaymentSucceeded_ConfirmsSavedBooking()
    {
        var type = await app.AddTicketTypeAsync(_eventId, capacity: 10);
        var bookingId = Guid.NewGuid();
        await PlaceAsync(bookingId, new TicketQuantity(type.Id, 2));

        await DeliverAsync(new PaymentSucceeded(Guid.NewGuid(), bookingId, DateTimeOffset.UtcNow));

        var saved = await app.InScopeAsync(services =>
            services.GetRequiredService<IBookingRepository>().FindAsync(bookingId, default));
        Assert.Equal(BookingStatus.Confirmed, saved!.Status);
        Assert.Equal(new Money(1000, "INR"), saved.Total);
    }

    [Fact]
    public async Task BookingClosedDeliveredTwice_ReleasesCapacityOnce()
    {
        var type = await app.AddTicketTypeAsync(_eventId, capacity: 10);
        var bookingId = Guid.NewGuid();
        await PlaceAsync(bookingId, new TicketQuantity(type.Id, 2));
        await PlaceAsync(Guid.NewGuid(), new TicketQuantity(type.Id, 3));
        var closed = new BookingClosed(
            bookingId, _eventId, "a@example.com", BookingCloseReason.ReservationExpired);

        await DeliverAsync(closed);
        await DeliverAsync(closed);

        Assert.Equal(3, await app.ReservedAsync(type.Id));
    }

    private Task<Booking?> PlaceAsync(Guid bookingId, params TicketQuantity[] tickets) =>
        app.InScopeAsync(services => services.GetRequiredService<PlaceBookingHandler>().HandleAsync(
            new PlaceBooking(bookingId, _eventId, new Customer(Guid.NewGuid(), "a@example.com"), tickets), default));

    // Stands in for the planned outbox dispatcher.
    private Task DeliverAsync<TEvent>(TEvent integrationEvent) where TEvent : IntegrationEvent =>
        app.InScopeAsync(async services =>
        {
            foreach (var handler in services.GetServices<IIntegrationEventHandler<TEvent>>())
            {
                await handler.HandleAsync(integrationEvent, default);
            }
        });
}
