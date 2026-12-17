using Piece2.Services;

namespace Quotes.Tests.Integration.Infrastructure;

// A controllable IClock. Tests move time with Set/Advance; nothing waits on real time.
public sealed class FakeClock(DateTimeOffset start) : IClock
{
    public DateTimeOffset UtcNow { get; private set; } = start;

    public void Set(DateTimeOffset utcNow) => UtcNow = utcNow;

    public void Advance(TimeSpan by) => UtcNow = UtcNow.Add(by);
}
