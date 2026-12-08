namespace Piece6.Services;

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}
