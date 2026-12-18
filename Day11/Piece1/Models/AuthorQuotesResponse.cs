namespace QuotesApi.Models;

/// <summary>
/// One author with all of their quotes. Serialises to the same shape as the
/// /author/slow baseline: { "author": "Name", "quotes": [ { "id", "author", "text" } ] }.
/// </summary>
public record AuthorQuotesResponse(string Author, List<QuoteResponse> Quotes);
