namespace CrowdPulse.Modules.Events.Domain;

public sealed class Event
{
    public Event(Guid id, string name, string venue, DateTimeOffset startsAt, int capacity)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);

        Id = id;
        Name = name;
        Venue = venue;
        StartsAt = startsAt;
        Capacity = capacity;
    }

    public Guid Id { get; }
    public string Name { get; }
    public string Venue { get; }
    public DateTimeOffset StartsAt { get; }
    public int Capacity { get; }
    public EventStatus Status { get; private set; } = EventStatus.Draft;

    public void Publish()
    {
        if (Status != EventStatus.Draft)
        {
            throw new InvalidOperationException("Only a draft event can be published.");
        }

        Status = EventStatus.Published;
    }

    public void Cancel() => Status = EventStatus.Cancelled;
}

public enum EventStatus
{
    Draft,
    Published,
    Cancelled
}
