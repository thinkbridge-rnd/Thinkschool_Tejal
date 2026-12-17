using FluentAssertions;
using Piece4.Models;

namespace Tests.Domain;

public class QuoteTests
{
    [Fact]
    public void Create_ValidValues_ReturnsTrimmedQuoteWithGeneratedId()
    {
        var result = Quote.Create("  Ada Lovelace  ", "  A useful quote.  ");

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
            $"\n{new string('b', 1000)}\t");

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
        var result = Quote.Create(author, "Valid text");

        result.Should().Be(
            new QuoteCreationResult.Failure(
                QuoteCreationError.AuthorRequired));
    }

    [Fact]
    public void Create_AuthorExceeding200Characters_ReturnsFailure()
    {
        var result = Quote.Create(new string('a', 201), "Valid text");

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
        var result = Quote.Create("Valid author", text);

        result.Should().Be(
            new QuoteCreationResult.Failure(
                QuoteCreationError.TextRequired));
    }

    [Fact]
    public void Create_TextExceeding1000Characters_ReturnsFailure()
    {
        var result = Quote.Create("Valid author", new string('a', 1001));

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
            Quote.Create("Valid author", "Valid text")).Value;

        quote.SoftDelete();

        quote.IsDeleted.Should().BeTrue();
    }
}
