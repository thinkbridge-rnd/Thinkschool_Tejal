namespace Piece2.Caching;

// Part of every cache key, and incremented after every write. Removing the tag does not stop a page
// load that is already running: it would store the old rows afterwards. With a new version it stores
// them under a key that is no longer read. In memory, so it covers one running application.
public sealed class QuotesCacheVersion
{
    private long _current;

    public long Current => Interlocked.Read(ref _current);

    public void Advance() => Interlocked.Increment(ref _current);
}
