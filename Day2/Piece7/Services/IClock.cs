namespace Piece7.Services;

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}
