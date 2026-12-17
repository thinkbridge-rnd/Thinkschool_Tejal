namespace Piece1.Services;

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}
