using System.Text.Json.Serialization;

namespace Piece2.Models;

public sealed class Quote
{
    private Quote()
    {
    }

    private Quote(string author, string text, string? createdBy, DateTime createdAt)
    {
        Id = Guid.NewGuid();
        Author = author;
        Text = text;
        CreatedBy = createdBy;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }

    public string Author { get; private set; } = string.Empty;

    public string Text { get; private set; } = string.Empty;

    public bool IsDeleted { get; private set; }

    // Identity of the authenticated caller who created the quote
    // (e.g. "internal:<user id>" or "entra:<object id>"). Null for quotes
    // created before creator tracking existed. Never sent in API responses.
    [JsonIgnore]
    public string? CreatedBy { get; private set; }

    // UTC time the quote was created. Null for quotes created before
    // creation time was tracked, because their real creation time is unknown.
    // Set once by Create; Update and SoftDelete never change it.
    public DateTime? CreatedAt { get; private set; }

    // Optional label for SQL set-operations practice. Null for untagged quotes;
    // when set, Category is set too. Not changed by Create or Update.
    public string? Tag { get; private set; }

    // "classic" or "modern" for tagged quotes; null for untagged quotes.
    public string? Category { get; private set; }

    // createdAt comes from the caller (the endpoint passes IClock's UTC time),
    // the same way Collection.AddItem receives addedAt.
    public static QuoteCreationResult Create(
        string? author,
        string? text,
        string? createdBy,
        DateTime createdAt)
    {
        var error = Validate(
            author, text, out var normalizedAuthor, out var normalizedText);

        if (error is not null)
            return new QuoteCreationResult.Failure(error.Value);

        return new QuoteCreationResult.Success(
            new Quote(normalizedAuthor, normalizedText, createdBy, createdAt));
    }

    // Changes author and text using the same rules as Create.
    // Id and CreatedBy never change. On failure the quote is left untouched.
    public QuoteCreationResult Update(string? author, string? text)
    {
        var error = Validate(
            author, text, out var normalizedAuthor, out var normalizedText);

        if (error is not null)
            return new QuoteCreationResult.Failure(error.Value);

        Author = normalizedAuthor;
        Text = normalizedText;

        return new QuoteCreationResult.Success(this);
    }

    public void SoftDelete() => IsDeleted = true;

    // Shared validation for Create and Update. Returns null when the values are valid.
    private static QuoteCreationError? Validate(
        string? author,
        string? text,
        out string normalizedAuthor,
        out string normalizedText)
    {
        normalizedAuthor = author?.Trim() ?? string.Empty;
        normalizedText = text?.Trim() ?? string.Empty;

        if (normalizedAuthor.Length == 0)
            return QuoteCreationError.AuthorRequired;

        if (normalizedAuthor.Length > 200)
            return QuoteCreationError.AuthorTooLong;

        if (normalizedText.Length == 0)
            return QuoteCreationError.TextRequired;

        if (normalizedText.Length > 1000)
            return QuoteCreationError.TextTooLong;

        return null;
    }
}

public abstract record QuoteCreationResult
{
    private QuoteCreationResult()
    {
    }

    public sealed record Success(Quote Value) : QuoteCreationResult;

    public sealed record Failure(QuoteCreationError Error)
        : QuoteCreationResult;
}

public enum QuoteCreationError
{
    AuthorRequired,
    AuthorTooLong,
    TextRequired,
    TextTooLong
}
