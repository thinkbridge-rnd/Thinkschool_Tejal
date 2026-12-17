using Piece6.Models;

namespace Piece6.Repositories;

public interface ICollectionRepository
{
    Task<Collection?> GetByIdAsync(Guid id, CancellationToken ct);

    Task<Collection> AddAsync(Collection collection, CancellationToken ct);

    Task UpdateAsync(Collection collection, CancellationToken ct);

    Task<bool> DeleteAsync(Guid id, CancellationToken ct);
}
