namespace Piece2.Models;

// Permanent record that a quote was created.
public sealed class QuoteAuditEntry(Guid quoteId, string author, DateTime createdAt)
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid QuoteId { get; private set; } = quoteId;

    public string Author { get; private set; } = author;

    // UTC time this entry was written.
    public DateTime CreatedAt { get; private set; } = createdAt;
}
