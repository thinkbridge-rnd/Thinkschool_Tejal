namespace Piece2.Services;

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}
