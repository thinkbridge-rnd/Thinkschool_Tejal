namespace Piece3.Services;

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}
