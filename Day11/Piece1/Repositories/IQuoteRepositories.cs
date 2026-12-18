
using QuotesApi.Models;

namespace QuotesApi.Repositories;

public interface IQuoteRepositories
{
    Task<(List<QuoteResponse> items, int totalCount)> GetPagedAsync(
        int page, int size, CancellationToken ct);

    Task<QuoteResponse> AddAsync(
        string authorName, string text, CancellationToken ct);

    Task<QuoteResponse?> GetByIdAsync(
        int id, CancellationToken ct);

    Task<List<QuoteResponse>> GetQuoteByAuthor(
        int id, CancellationToken ct);

    Task<bool> DeleteAsync(
        int id, CancellationToken ct);
}
