namespace QuotesApi.Models;

/// <summary>
/// Public shape of a quote. Matches the Week-1 contract exactly:
/// { "id": 1, "author": "Name", "text": "..." }, where author is the name string.
/// </summary>
public record QuoteResponse(int Id, string Author, string Text);
