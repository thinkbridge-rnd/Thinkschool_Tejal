using CrowdPulse.Modules.CheckIn.Domain;

namespace CrowdPulse.UnitTests;

public class AdmissionTicketTests
{
    private static readonly Guid EventId = Guid.NewGuid();
    private readonly AdmissionTicket _ticket = new(Guid.NewGuid(), EventId);

    [Fact]
    public void SecondScan_IsRefused()
    {
        Assert.Equal(CheckInResult.Admitted, _ticket.CheckIn(EventId, DateTimeOffset.UnixEpoch));
        Assert.Equal(CheckInResult.AlreadyCheckedIn, _ticket.CheckIn(EventId, DateTimeOffset.UnixEpoch));
    }

    [Fact]
    public void VoidedTicket_IsRefused()
    {
        _ticket.Void();

        Assert.Equal(CheckInResult.Voided, _ticket.CheckIn(EventId, DateTimeOffset.UnixEpoch));
    }

    [Fact]
    public void TicketForAnotherEvent_IsRefused() =>
        Assert.Equal(CheckInResult.WrongEvent, _ticket.CheckIn(Guid.NewGuid(), DateTimeOffset.UnixEpoch));
}
