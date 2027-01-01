using System.Security.Cryptography;

namespace CrowdPulse.Modules.CheckIn.Domain;

/// <summary>One person's entry. Created only for a confirmed booking and voided when that booking closes.</summary>
public sealed class AdmissionTicket(Guid bookingId, Guid eventId)
{
    public Guid BookingId { get; } = bookingId;
    public Guid EventId { get; } = eventId;

    /// <summary>The QR content: random, so it cannot be guessed and reveals nothing.</summary>
    public string Code { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    public DateTimeOffset? CheckedInAt { get; private set; }
    public bool Voided { get; private set; }

    public CheckInResult CheckIn(Guid eventId, DateTimeOffset now)
    {
        if (eventId != EventId)
        {
            return CheckInResult.WrongEvent;
        }

        if (Voided)
        {
            return CheckInResult.Voided;
        }

        if (CheckedInAt is not null)
        {
            return CheckInResult.AlreadyCheckedIn;
        }

        CheckedInAt = now;
        return CheckInResult.Admitted;
    }

    public void Void() => Voided = true;
}

public enum CheckInResult
{
    Admitted,
    AlreadyCheckedIn,
    Voided,
    WrongEvent
}
