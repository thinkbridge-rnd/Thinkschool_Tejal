namespace CrowdPulse.BuildingBlocks;

/// <summary>
/// A fact published to other modules through a Contracts project.
/// Delivery is at-least-once, so consumers deduplicate on <see cref="Id"/>.
/// </summary>
public abstract record IntegrationEvent
{
    public Guid Id { get; init; } = Guid.NewGuid();
}

public interface IIntegrationEventHandler<in TEvent> where TEvent : IntegrationEvent
{
    Task HandleAsync(TEvent integrationEvent, CancellationToken cancellationToken);
}
