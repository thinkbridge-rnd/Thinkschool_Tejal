using FluentAssertions;
using Piece2.Models;

namespace Quotes.Tests.Unit.Models;

public class PermissionsTests
{
    [Theory]
    [InlineData("quotes.write")]
    [InlineData("quotes.admin")]
    public void IsKnown_CatalogPermission_ReturnsTrue(string name)
    {
        // Arrange
        var permission = name;

        // Act
        var isKnown = Permissions.IsKnown(permission);

        // Assert
        isKnown.Should().BeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("Quotes.Write")]   // case-sensitive
    [InlineData("QUOTES.ADMIN")]
    [InlineData(" quotes.write")]  // not trimmed
    [InlineData("quotes.read")]
    [InlineData("access_as_user")] // Entra scope, not a permission
    public void IsKnown_NameNotInCatalog_ReturnsFalse(string? name)
    {
        // Arrange
        var permission = name;

        // Act
        var isKnown = Permissions.IsKnown(permission);

        // Assert
        isKnown.Should().BeFalse();
    }

    [Fact]
    public void All_Catalog_ContainsExactlyWriteAndAdmin()
    {
        // Arrange
        string[] expected = ["quotes.write", "quotes.admin"];

        // Act
        var all = Permissions.All;

        // Assert
        all.Should().BeEquivalentTo(expected);
    }
}
