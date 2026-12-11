namespace Piece4.Services;

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}
