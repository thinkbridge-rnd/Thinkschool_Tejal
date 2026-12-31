using Piece2.Models;
using Piece2.Outbox;
using Piece2.Repositories;

namespace Quotes.Tests.Integration.Infrastructure;

// Simulates an unexpected infrastructure failure (e.g. the database going away)
// so the middleware's 500 path can be exercised through the real HTTP pipeline.
public sealed class FailingQuoteRepository : IQuoteRepositories
{
    // Internal detail that must never reach the client.
    public const string SecretMessage = "Simulated failure: connection string Server=db-internal-01";

    public Task<(List<Quote> items, int totalCount)> GetPagedAsync(int page, int size, CancellationToken ct) =>
        throw new InvalidOperationException(SecretMessage);

    public Task<Quote> AddAsync(Quote quote, OutboxMessage outboxMessage, CancellationToken ct) =>
        throw new InvalidOperationException(SecretMessage);

    public Task<Quote?> GetByIdAsync(Guid id, CancellationToken ct) =>
        throw new InvalidOperationException(SecretMessage);

    public Task<List<Quote>?> GetByIdsAsync(IEnumerable<Guid> quoteIds, CancellationToken ct) =>
        throw new InvalidOperationException(SecretMessage);

    public Task UpdateAsync(Quote quote, CancellationToken ct) =>
        throw new InvalidOperationException(SecretMessage);

    public Task<bool> DeleteAsync(Guid id, CancellationToken ct) =>
        throw new InvalidOperationException(SecretMessage);
}
