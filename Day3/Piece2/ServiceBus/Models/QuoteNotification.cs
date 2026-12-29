namespace Piece2.Models;

// A simulated notification about a new quote: stored, never sent.
public sealed class QuoteNotification(Guid quoteId, string text, DateTime createdAt)
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid QuoteId { get; private set; } = quoteId;

    public string Text { get; private set; } = text;

    // UTC time this notification was written.
    public DateTime CreatedAt { get; private set; } = createdAt;
}
