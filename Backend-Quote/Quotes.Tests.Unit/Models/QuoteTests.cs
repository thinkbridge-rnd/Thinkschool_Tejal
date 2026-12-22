using FluentAssertions;
using Piece2.Models;

namespace Quotes.Tests.Unit.Models;

public class QuoteTests
{
    // Fixed creation time passed to Create, as the endpoint passes IClock's UTC time.
    private static readonly DateTime CreatedAt =
        new(2026, 12, 14, 9, 30, 15, 123, DateTimeKind.Utc);

    [Fact]
    public void Create_GivenCreatedAt_StoresExactUtcTimestamp()
    {
        // Arrange
        var createdAt = new DateTime(2030, 1, 2, 3, 4, 5, 678, DateTimeKind.Utc);

        // Act
        var result = Quote.Create("Author", "Text", createdBy: null, createdAt);

        // Assert
        var quote = result.Should().BeOfType<QuoteCreationResult.Success>().Which.Value;
        quote.CreatedAt.Should().Be(createdAt);
        quote.CreatedAt!.Value.Kind.Should().Be(DateTimeKind.Utc);
    }

    [Fact]
    public void Create_ValidAuthorTextAndCreator_ReturnsSuccessWithTrimmedValues()
    {
        // Arrange
        const string author = "  Ada Lovelace  ";
        const string text = "\tThat brain of mine is something more than merely mortal.\n";
        const string createdBy = "internal:7d9f0c1e-0000-0000-0000-000000000001";

        // Act
        var result = Quote.Create(author, text, createdBy, CreatedAt);

        // Assert
        var quote = result.Should().BeOfType<QuoteCreationResult.Success>().Which.Value;
        quote.Id.Should().NotBeEmpty();
        quote.Author.Should().Be("Ada Lovelace");
        quote.Text.Should().Be("That brain of mine is something more than merely mortal.");
        quote.CreatedBy.Should().Be(createdBy);
        quote.IsDeleted.Should().BeFalse();
    }

    [Fact]
    public void Create_NullCreator_ReturnsSuccessWithNullCreatedBy()
    {
        // Arrange
        string? createdBy = null;

        // Act
        var result = Quote.Create("Author", "Text", createdBy, CreatedAt);

        // Assert
        result.Should().BeOfType<QuoteCreationResult.Success>()
            .Which.Value.CreatedBy.Should().BeNull();
    }

    [Fact]
    public void Create_CalledTwiceWithSameValues_GeneratesDistinctIds()
    {
        // Arrange
        const string author = "Author";
        const string text = "Text";

        // Act
        var first = Quote.Create(author, text, createdBy: null, CreatedAt);
        var second = Quote.Create(author, text, createdBy: null, CreatedAt);

        // Assert
        var firstId = first.Should().BeOfType<QuoteCreationResult.Success>().Which.Value.Id;
        var secondId = second.Should().BeOfType<QuoteCreationResult.Success>().Which.Value.Id;
        firstId.Should().NotBe(secondId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\r\n")]
    public void Create_MissingAuthor_ReturnsAuthorRequired(string? author)
    {
        // Arrange
        const string text = "Valid text";

        // Act
        var result = Quote.Create(author, text, createdBy: null, CreatedAt);

        // Assert
        result.Should().Be(new QuoteCreationResult.Failure(QuoteCreationError.AuthorRequired));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\r\n")]
    public void Create_MissingText_ReturnsTextRequired(string? text)
    {
        // Arrange
        const string author = "Valid author";

        // Act
        var result = Quote.Create(author, text, createdBy: null, CreatedAt);

        // Assert
        result.Should().Be(new QuoteCreationResult.Failure(QuoteCreationError.TextRequired));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(200)]
    public void Create_AuthorWithinLimit_ReturnsSuccess(int authorLength)
    {
        // Arrange
        var author = new string('a', authorLength);

        // Act
        var result = Quote.Create(author, "Valid text", createdBy: null, CreatedAt);

        // Assert
        result.Should().BeOfType<QuoteCreationResult.Success>()
            .Which.Value.Author.Should().HaveLength(authorLength);
    }

    [Theory]
    [InlineData(201)]
    [InlineData(500)]
    public void Create_AuthorOver200Characters_ReturnsAuthorTooLong(int authorLength)
    {
        // Arrange
        var author = new string('a', authorLength);

        // Act
        var result = Quote.Create(author, "Valid text", createdBy: null, CreatedAt);

        // Assert
        result.Should().Be(new QuoteCreationResult.Failure(QuoteCreationError.AuthorTooLong));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1000)]
    public void Create_TextWithinLimit_ReturnsSuccess(int textLength)
    {
        // Arrange
        var text = new string('t', textLength);

        // Act
        var result = Quote.Create("Valid author", text, createdBy: null, CreatedAt);

        // Assert
        result.Should().BeOfType<QuoteCreationResult.Success>()
            .Which.Value.Text.Should().HaveLength(textLength);
    }

    [Theory]
    [InlineData(1001)]
    [InlineData(5000)]
    public void Create_TextOver1000Characters_ReturnsTextTooLong(int textLength)
    {
        // Arrange
        var text = new string('t', textLength);

        // Act
        var result = Quote.Create("Valid author", text, createdBy: null, CreatedAt);

        // Assert
        result.Should().Be(new QuoteCreationResult.Failure(QuoteCreationError.TextTooLong));
    }

    [Fact]
    public void Create_ValuesAtLimitPlusSurroundingWhitespace_MeasuresLengthAfterTrimming()
    {
        // Arrange
        var author = $"   {new string('a', 200)}   ";
        var text = $"\n{new string('t', 1000)}\t";

        // Act
        var result = Quote.Create(author, text, createdBy: null, CreatedAt);

        // Assert
        var quote = result.Should().BeOfType<QuoteCreationResult.Success>().Which.Value;
        quote.Author.Should().HaveLength(200);
        quote.Text.Should().HaveLength(1000);
    }

    [Theory]
    [InlineData(null, null, QuoteCreationError.AuthorRequired)]
    [InlineData("", "", QuoteCreationError.AuthorRequired)]
    [InlineData("TOO_LONG", null, QuoteCreationError.AuthorTooLong)]
    [InlineData("TOO_LONG", "TOO_LONG", QuoteCreationError.AuthorTooLong)]
    public void Create_AuthorAndTextBothInvalid_ReportsAuthorErrorFirst(
        string? author, string? text, QuoteCreationError expectedError)
    {
        // Arrange ("TOO_LONG" stands for a value over every length limit)
        var tooLong = new string('x', 1001);
        author = author == "TOO_LONG" ? tooLong : author;
        text = text == "TOO_LONG" ? tooLong : text;

        // Act
        var result = Quote.Create(author, text, createdBy: null, CreatedAt);

        // Assert
        result.Should().Be(new QuoteCreationResult.Failure(expectedError));
    }
}
