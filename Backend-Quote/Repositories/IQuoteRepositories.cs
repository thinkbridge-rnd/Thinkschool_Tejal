
using Piece2.Models;

namespace Piece2.Repositories;

public interface IQuoteRepositories
{
    Task<(List<Quote> items, int totalCount)> GetPagedAsync(
        int page, int size, CancellationToken ct);

    Task<Quote> AddAsync(
        Quote quote, CancellationToken ct);

    Task<Quote?> GetByIdAsync(
        Guid id, CancellationToken ct);

    Task UpdateAsync(
        Quote quote, CancellationToken ct);

    Task<bool> DeleteAsync(
        Guid id, CancellationToken ct);
}
