
using FluentAssertions;
using Piece6.Models;
using Piece6.Exceptions;

namespace Tests.Domain;

public class CollectionTests
{
    [Fact]
    public void Constructor_EmptyName_ThrowsException()
    {
        Action act = () => new Collection("", Guid.NewGuid());

        act.Should().Throw<InvalidCollectionNameException>();
    }

    [Fact]
    public void Constructor_NameExceeding80Characters_ThrowsException()
    {
        Action act = () => new Collection(new string('a', 81), Guid.NewGuid());

        act.Should().Throw<InvalidCollectionNameException>();
    }

    [Fact]
    public void AddItem_51stItem_ThrowsException()
    {
        var collection = new Collection("Testing", Guid.NewGuid());
        for (int i = 0; i < 50; i++)
            collection.AddItem(Guid.NewGuid(), DateTime.UtcNow);

        Action act = () => collection.AddItem(Guid.NewGuid(), DateTime.UtcNow);

        act.Should().Throw<CollectionItemLimitExceededException>();
    }

    [Fact]
    public void AddItem_DuplicateQuoteId_ThrowsException()
    {
        var collection = new Collection("Testing", Guid.NewGuid());
        var quoteId = Guid.NewGuid();
        collection.AddItem(quoteId, DateTime.UtcNow);

        Action act = () => collection.AddItem(quoteId, DateTime.UtcNow);

        act.Should().Throw<DuplicateCollectionItemException>();
    }

    [Fact]
    public void RemoveItem_NonExistentQuote_ThrowsException()
    {
        var collection = new Collection("Testing", Guid.NewGuid());

        Action act = () => collection.RemoveItem(Guid.NewGuid());

        act.Should().Throw<CollectionItemNotFoundException>();
    }

    [Fact]
    public void AddThenRemove_LeavesCollectionEmpty()
    {
        var collection = new Collection("Testing", Guid.NewGuid());
        var quoteId = Guid.NewGuid();
        collection.AddItem(quoteId, DateTime.UtcNow);

        collection.RemoveItem(quoteId);

        collection.Items.Should().BeEmpty();
    }
}
