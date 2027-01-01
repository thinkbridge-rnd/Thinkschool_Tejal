using CrowdPulse.BuildingBlocks;

namespace CrowdPulse.Modules.CheckIn.Contracts;

public sealed record TicketsIssued(
    Guid BookingId, Guid EventId, string CustomerEmail, IReadOnlyList<string> QrCodes) : IntegrationEvent;
