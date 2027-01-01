using CrowdPulse.BuildingBlocks;

namespace CrowdPulse.Modules.Events.Contracts;

public sealed record EventPublished(Guid EventId, string Name, DateTimeOffset StartsAt, int Capacity) : IntegrationEvent;

public sealed record EventRescheduled(Guid EventId, DateTimeOffset NewStartsAt) : IntegrationEvent;

public sealed record EventCancelled(Guid EventId, string Reason) : IntegrationEvent;
