namespace Piece6.Models;

public sealed class Quote
{
    private Quote()
    {
    }

    private Quote(string author, string text)
    {
        Id = Guid.NewGuid();
        Author = author;
        Text = text;
    }

    public Guid Id { get; private set; }

    public string Author { get; private set; } = string.Empty;

    public string Text { get; private set; } = string.Empty;

    public bool IsDeleted { get; private set; }

    public static QuoteCreationResult Create(string? author, string? text)
    {
        var normalizedAuthor = author?.Trim();

        if (string.IsNullOrEmpty(normalizedAuthor))
            return new QuoteCreationResult.Failure(
                QuoteCreationError.AuthorRequired);

        if (normalizedAuthor.Length > 200)
            return new QuoteCreationResult.Failure(
                QuoteCreationError.AuthorTooLong);

        var normalizedText = text?.Trim();

        if (string.IsNullOrEmpty(normalizedText))
            return new QuoteCreationResult.Failure(
                QuoteCreationError.TextRequired);

        if (normalizedText.Length > 1000)
            return new QuoteCreationResult.Failure(
                QuoteCreationError.TextTooLong);

        return new QuoteCreationResult.Success(
            new Quote(normalizedAuthor, normalizedText));
    }

    public void SoftDelete() => IsDeleted = true;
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
