namespace QuotesApi.Models;

/// <summary>
/// One flat row of the Authors LEFT JOIN Quotes read used by the Dapper endpoint.
/// QuoteId and Text are null on the single row of an author who has no quotes.
/// A class with settable properties (not a positional record) so Dapper can map
/// SQLite's INTEGER (Int64) columns onto int by property, without needing a
/// constructor whose parameter types match the reader exactly.
/// </summary>
public sealed class AuthorQuoteRow
{
    public int AuthorId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int? QuoteId { get; set; }
    public string? Text { get; set; }
}
