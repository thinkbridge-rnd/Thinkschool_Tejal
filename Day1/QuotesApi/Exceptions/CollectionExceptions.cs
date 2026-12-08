namespace QuotesApi.Exceptions;

public sealed class InvalidCollectionNameException(string message)
    : Exception(message)
{
}

public sealed class DuplicateCollectionItemException(Guid quoteId)
    : Exception($"Quote '{quoteId}' is already in this collection.")
{
}

public sealed class CollectionItemLimitExceededException()
    : Exception("A collection cannot contain more than 50 items.")
{
}

public sealed class CollectionItemNotFoundException(Guid quoteId)
    : Exception($"Quote '{quoteId}' is not in this collection.")
{
}
