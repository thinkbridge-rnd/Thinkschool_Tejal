namespace QuotesApi.Models;

public sealed class CollectionItem
{
    private CollectionItem()
    {
    }

    internal CollectionItem(Guid quoteId, DateTime addedAt)
    {
        QuoteId = quoteId;
        AddedAt = addedAt;
    }

    public Guid QuoteId { get; private set; }

    public DateTime AddedAt { get; private set; }
}
