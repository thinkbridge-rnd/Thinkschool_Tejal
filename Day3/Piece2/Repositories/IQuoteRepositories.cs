
using Piece2.Models;
using Piece2.Outbox;

namespace Piece2.Repositories;

public interface IQuoteRepositories
{
    Task<(List<Quote> items, int totalCount)> GetPagedAsync(
        int page, int size, CancellationToken ct);

    // Saves both or neither.
    Task<Quote> AddAsync(
        Quote quote, OutboxMessage outboxMessage, CancellationToken ct);

    Task<Quote?> GetByIdAsync(
        Guid id, CancellationToken ct);

    Task<List<Quote>?> GetByIdsAsync(IEnumerable<Guid> quoteIds, CancellationToken ct);

    Task UpdateAsync(
        Quote quote, CancellationToken ct);

    Task<bool> DeleteAsync(
        Guid id, CancellationToken ct);
}
