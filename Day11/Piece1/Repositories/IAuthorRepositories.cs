namespace QuotesApi.Repositories;

using QuotesApi.Models;

public interface IAuthorRepositories
{
    public Task<List<Author>> GetAuthorsAsync();

    public IAsyncEnumerable<AuthorQuotesResponse> StreamAuthorsWithQuotesAsync(CancellationToken ct);
}