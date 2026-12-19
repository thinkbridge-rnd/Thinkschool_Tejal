namespace QuotesApi.Repositories;

using QuotesApi.Models;

/// <summary>
/// Dapper counterpart of <see cref="IAuthorRepositories.StreamAuthorsWithQuotesAsync"/>,
/// kept separate so the EF Core implementation stays untouched for benchmarking.
/// </summary>
public interface IAuthorDapperRepositories
{
    public IAsyncEnumerable<AuthorQuotesResponse> StreamAuthorsWithQuotesAsync(CancellationToken ct);
}
