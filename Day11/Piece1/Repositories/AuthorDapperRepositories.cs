using System.Runtime.CompilerServices;
using Dapper;
using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Repositories;

/// <summary>
/// The same single-query read as the EF Core /author/fast endpoint, executed with Dapper
/// on the DbContext's own connection (no second connection string or configuration).
/// </summary>
public class AuthorDapperRepositories : IAuthorDapperRepositories
{
    // Same statement EF Core generates for AuthorRepositories.StreamAuthorsWithQuotesAsync:
    // one row per quote, plus one row with a null quote for an author without quotes,
    // ordered so that each author's rows are contiguous and quotes are in Id order.
    private const string AuthorsWithQuotesSql = """
        SELECT
            a.Id AS AuthorId,
            a.Name,
            q.Id AS QuoteId,
            q.Text
        FROM Authors AS a
        LEFT JOIN Quotes AS q ON a.Id = q.AuthorId
        ORDER BY a.Id, q.Id;
        """;

    private readonly QuotesDbContext _context;

    public AuthorDapperRepositories(QuotesDbContext context)
    {
        _context = context;
    }

    public async IAsyncEnumerable<AuthorQuotesResponse> StreamAuthorsWithQuotesAsync(
        [EnumeratorCancellation] CancellationToken ct)
    {
        // The connection is owned by the DbContext: do not dispose it here.
        // Dapper opens it if it is closed and closes it again when the reader is done.
        var connection = _context.Database.GetDbConnection();

        // Unbuffered: rows are mapped one at a time as the reader advances.
        // QueryUnbufferedAsync has no CancellationToken parameter; the token reaches
        // ExecuteReaderAsync/ReadAsync through WithCancellation ([EnumeratorCancellation]).
        var rows = connection
            .QueryUnbufferedAsync<AuthorQuoteRow>(AuthorsWithQuotesSql)
            .WithCancellation(ct);

        int currentId = 0;
        string? currentName = null;
        List<QuoteResponse>? quotes = null;

        await foreach (var r in rows)
        {
            if (quotes is null || r.AuthorId != currentId)
            {
                if (quotes is not null)
                    yield return new AuthorQuotesResponse(currentName!, quotes);

                currentId = r.AuthorId;
                currentName = r.Name;
                quotes = [];
            }

            if (r.QuoteId is int id)
                quotes.Add(new QuoteResponse(id, currentName!, r.Text!));
        }

        if (quotes is not null)
            yield return new AuthorQuotesResponse(currentName!, quotes);
    }
}
