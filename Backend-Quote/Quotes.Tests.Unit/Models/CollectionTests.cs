using FluentAssertions;
using Piece2.Exceptions;
using Piece2.Models;

namespace Quotes.Tests.Unit.Models;

// The collection-name validation performed by the Collection constructor.
public class CollectionTests
{
    [Theory]
    [InlineData("abc", "abc")]
    [InlineData("  My favourites  ", "My favourites")]
    [InlineData("  abc  ", "abc")] // 7 characters raw, 3 after trimming
    public void Constructor_ValidName_StoresTrimmedName(string name, string expectedName)
    {
        // Arrange
        var ownerId = Guid.NewGuid();

        // Act
        var collection = new Collection(name, ownerId);

        // Assert
        collection.Name.Should().Be(expectedName);
        collection.OwnerId.Should().Be(ownerId);
        collection.Items.Should().BeEmpty();
    }

    [Fact]
    public void Constructor_NameOfExactly80Characters_Succeeds()
    {
        // Arrange
        var name = new string('n', 80);

        // Act
        var collection = new Collection(name, Guid.NewGuid());

        // Assert
        collection.Name.Should().HaveLength(80);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_MissingName_ThrowsEmptyNameError(string? name)
    {
        // Arrange
        var ownerId = Guid.NewGuid();

        // Act
        var act = () => new Collection(name!, ownerId);

        // Assert
        act.Should().Throw<InvalidCollectionNameException>()
            .WithMessage("Collection name must not be empty or whitespace.");
    }

    [Theory]
    [InlineData("ab")]
    [InlineData("  ab  ")] // long enough raw, too short after trimming
    [InlineData("TOO_LONG")]
    public void Constructor_NameOutside3To80Characters_ThrowsLengthError(string name)
    {
        // Arrange ("TOO_LONG" stands for an 81-character name)
        var actualName = name == "TOO_LONG" ? new string('n', 81) : name;

        // Act
        var act = () => new Collection(actualName, Guid.NewGuid());

        // Assert
        act.Should().Throw<InvalidCollectionNameException>()
            .WithMessage("Collection name must contain between 3 and 80 characters.");
    }
}
