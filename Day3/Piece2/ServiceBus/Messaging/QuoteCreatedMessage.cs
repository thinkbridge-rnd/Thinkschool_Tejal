namespace Piece2.Messaging;

// Published once per created quote. MessageId identifies the event, so every delivery of the
// same event must carry the same value. Author is the author at creation time: the quote can be
// edited before the message is handled.
public sealed record QuoteCreatedMessage(string MessageId, Guid QuoteId, string Author)
{
    // The id depends only on the quote, so publishing the event again repeats the same id.
    public static QuoteCreatedMessage Create(Guid quoteId, string author) =>
        new($"quote-created:{quoteId}", quoteId, author);
}
