using Piece2.Exceptions;

namespace Piece2.Models;

public sealed class Collection
{
    private readonly List<CollectionItem> _items = [];

    private Collection()
    {
    }

    // ownerId is the caller's owner key ("internal:{sub}" or "entra:{oid}"),
    // the same format as Quote.CreatedBy. It never changes after creation.
    public Collection(string name, string ownerId)
    {
        if (string.IsNullOrWhiteSpace(ownerId))
            throw new ArgumentException(
                "Collection owner must not be empty or whitespace.", nameof(ownerId));

        Id = Guid.NewGuid();
        Name = NormalizeName(name);
        OwnerId = ownerId;
    }

    public Guid Id { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public string OwnerId { get; private set; } = string.Empty;

    private int Version { get; set; }

    public IReadOnlyCollection<CollectionItem> Items => _items.AsReadOnly();

    // Ordinal: owner keys are identifiers, so "internal:1" never matches "Internal:1".
    public bool IsOwnedBy(string? ownerKey) =>
        ownerKey is not null &&
        string.Equals(OwnerId, ownerKey, StringComparison.Ordinal);

    public void AddItem(Guid quoteId, DateTime addedAt)
    {
        if (_items.Any(item => item.QuoteId == quoteId))
            throw new DuplicateCollectionItemException(quoteId);

        if (_items.Count >= 50)
            throw new CollectionItemLimitExceededException();

        _items.Add(new CollectionItem(quoteId, addedAt));
        Version++;
    }

    public void RemoveItem(Guid quoteId)
    {
        var item = _items.FirstOrDefault(item => item.QuoteId == quoteId);

        if (item is null)
            throw new CollectionItemNotFoundException(quoteId);

        _items.Remove(item);
        Version++;
    }

    private static string NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidCollectionNameException(
                "Collection name must not be empty or whitespace.");

        var normalizedName = name.Trim();

        if (normalizedName.Length is < 3 or > 80)
            throw new InvalidCollectionNameException(
                "Collection name must contain between 3 and 80 characters.");

        return normalizedName;
    }
}
