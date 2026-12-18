using FluentAssertions;
using Piece2.Models;

namespace Tests.Domain;

public class QuoteTests
{
    // Fixed creation time passed to Create, as the endpoint passes IClock's UTC time.
    private static readonly DateTime CreatedAt =
        new(2026, 12, 14, 9, 30, 15, 123, DateTimeKind.Utc);

    [Fact]
    public void Create_ValidValues_ReturnsTrimmedQuoteWithGeneratedId()
    {
        var result = Quote.Create("  Ada Lovelace  ", "  A useful quote.  ", createdBy: null, CreatedAt);

        var quote = result.Should()
            .BeOfType<QuoteCreationResult.Success>()
            .Which.Value;

        quote.Id.Should().NotBeEmpty();
        quote.Author.Should().Be("Ada Lovelace");
        quote.Text.Should().Be("A useful quote.");
        quote.IsDeleted.Should().BeFalse();
    }

    [Fact]
    public void Create_ValuesAtMaximumLengths_Succeeds()
    {
        var result = Quote.Create(
            $" {new string('a', 200)} ",
            $"\n{new string('b', 1000)}\t",
            createdBy: null, CreatedAt);

        var quote = result.Should()
            .BeOfType<QuoteCreationResult.Success>()
            .Which.Value;

        quote.Author.Should().HaveLength(200);
        quote.Text.Should().HaveLength(1000);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Create_EmptyOrWhitespaceAuthor_ReturnsFailure(string? author)
    {
        var result = Quote.Create(author, "Valid text", createdBy: null, CreatedAt);

        result.Should().Be(
            new QuoteCreationResult.Failure(
                QuoteCreationError.AuthorRequired));
    }

    [Fact]
    public void Create_AuthorExceeding200Characters_ReturnsFailure()
    {
        var result = Quote.Create(new string('a', 201), "Valid text", createdBy: null, CreatedAt);

        result.Should().Be(
            new QuoteCreationResult.Failure(
                QuoteCreationError.AuthorTooLong));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Create_EmptyOrWhitespaceText_ReturnsFailure(string? text)
    {
        var result = Quote.Create("Valid author", text, createdBy: null, CreatedAt);

        result.Should().Be(
            new QuoteCreationResult.Failure(
                QuoteCreationError.TextRequired));
    }

    [Fact]
    public void Create_TextExceeding1000Characters_ReturnsFailure()
    {
        var result = Quote.Create("Valid author", new string('a', 1001), createdBy: null, CreatedAt);

        result.Should().Be(
            new QuoteCreationResult.Failure(
                QuoteCreationError.TextTooLong));
    }

    [Fact]
    public void Text_HasNoPublicSetter()
    {
        var setter = typeof(Quote)
            .GetProperty(nameof(Quote.Text))!
            .GetSetMethod();

        setter.Should().BeNull();
    }

    [Fact]
    public void SoftDelete_SetsIsDeleted()
    {
        var quote = ((QuoteCreationResult.Success)
            Quote.Create("Valid author", "Valid text", createdBy: null, CreatedAt)).Value;

        quote.SoftDelete();

        quote.IsDeleted.Should().BeTrue();
    }

    private const string Creator = "internal:11111111-1111-1111-1111-111111111111";

    private static Quote NewQuote(string? createdBy = Creator) =>
        ((QuoteCreationResult.Success)
            Quote.Create("Original author", "Original text", createdBy, CreatedAt)).Value;

    [Fact]
    public void Create_WithCreator_StoresCreatedBy()
    {
        var quote = NewQuote();

        quote.CreatedBy.Should().Be(Creator);
    }

    [Fact]
    public void Create_WithoutCreator_LeavesCreatedByNull()
    {
        var quote = NewQuote(createdBy: null);

        quote.CreatedBy.Should().BeNull();
    }

    [Fact]
    public void CreatedBy_HasNoPublicSetter()
    {
        var setter = typeof(Quote)
            .GetProperty(nameof(Quote.CreatedBy))!
            .GetSetMethod();

        setter.Should().BeNull();
    }

    [Fact]
    public void CreatedBy_IsNotSerializedToJson()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(NewQuote());

        json.Should().NotContain("CreatedBy")
            .And.NotContain(Creator);
    }

    [Fact]
    public void Update_ValidValues_ChangesTrimmedAuthorAndText()
    {
        var quote = NewQuote();

        var result = quote.Update("  New author  ", "  New text  ");

        result.Should().BeOfType<QuoteCreationResult.Success>()
            .Which.Value.Should().BeSameAs(quote);
        quote.Author.Should().Be("New author");
        quote.Text.Should().Be("New text");
    }

    [Fact]
    public void Update_PreservesIdAndCreatedBy()
    {
        var quote = NewQuote();
        var originalId = quote.Id;

        quote.Update("New author", "New text");

        quote.Id.Should().Be(originalId);
        quote.CreatedBy.Should().Be(Creator);
    }

    [Fact]
    public void Create_StoresGivenCreatedAtExactly()
    {
        var quote = NewQuote();

        quote.CreatedAt.Should().Be(CreatedAt);
        quote.CreatedAt!.Value.Kind.Should().Be(DateTimeKind.Utc);
    }

    [Fact]
    public void CreatedAt_HasNoPublicSetter()
    {
        var setter = typeof(Quote)
            .GetProperty(nameof(Quote.CreatedAt))!
            .GetSetMethod();

        setter.Should().BeNull();
    }

    [Fact]
    public void Update_ValidValues_PreservesCreatedAt()
    {
        var quote = NewQuote();

        quote.Update("New author", "New text");

        quote.CreatedAt.Should().Be(CreatedAt);
    }

    [Fact]
    public void Update_InvalidValues_PreservesCreatedAt()
    {
        var quote = NewQuote();

        quote.Update(author: null, "Valid text");

        quote.CreatedAt.Should().Be(CreatedAt);
    }

    [Fact]
    public void SoftDelete_PreservesCreatedAt()
    {
        var quote = NewQuote();

        quote.SoftDelete();

        quote.CreatedAt.Should().Be(CreatedAt);
    }

    [Theory]
    [InlineData(null, "Valid text", QuoteCreationError.AuthorRequired)]
    [InlineData("  ", "Valid text", QuoteCreationError.AuthorRequired)]
    [InlineData("Valid author", null, QuoteCreationError.TextRequired)]
    [InlineData("Valid author", "  ", QuoteCreationError.TextRequired)]
    public void Update_InvalidValues_ReturnsFailureAndLeavesQuoteUnchanged(
        string? author, string? text, QuoteCreationError expected)
    {
        var quote = NewQuote();

        var result = quote.Update(author, text);

        result.Should().Be(new QuoteCreationResult.Failure(expected));
        quote.Author.Should().Be("Original author");
        quote.Text.Should().Be("Original text");
    }

    [Fact]
    public void Update_ValuesTooLong_ReturnsFailure()
    {
        var quote = NewQuote();

        quote.Update(new string('a', 201), "Valid text")
            .Should().Be(new QuoteCreationResult.Failure(QuoteCreationError.AuthorTooLong));
        quote.Update("Valid author", new string('b', 1001))
            .Should().Be(new QuoteCreationResult.Failure(QuoteCreationError.TextTooLong));
        quote.Author.Should().Be("Original author");
    }
}
