using System.ComponentModel.DataAnnotations;
using FluentAssertions;
using Piece2.Endpoints;

namespace Quotes.Tests.Unit.Endpoints;

// The [Required] and [StringLength] rules declared on UpdateQuoteRequest,
// evaluated with the standard DataAnnotations validator.
public class UpdateQuoteRequestTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(200, 1000)]
    public void Validate_AuthorAndTextWithinLimits_ReturnsNoErrors(int authorLength, int textLength)
    {
        // Arrange
        var request = new UpdateQuoteRequest
        {
            Author = new string('a', authorLength),
            Text = new string('t', textLength)
        };
        var errors = new List<ValidationResult>();

        // Act
        var isValid = Validator.TryValidateObject(
            request, new ValidationContext(request), errors, validateAllProperties: true);

        // Assert
        isValid.Should().BeTrue();
        errors.Should().BeEmpty();
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("", 0)]
    [InlineData("   ", 0)]
    [InlineData(null, 201)]
    public void Validate_InvalidAuthor_ReturnsAuthorError(string? author, int generatedLength)
    {
        // Arrange (generatedLength > 0 replaces the author with a value of that length)
        var request = new UpdateQuoteRequest
        {
            Author = generatedLength > 0 ? new string('a', generatedLength) : author!,
            Text = "Valid text"
        };
        var errors = new List<ValidationResult>();

        // Act
        var isValid = Validator.TryValidateObject(
            request, new ValidationContext(request), errors, validateAllProperties: true);

        // Assert
        isValid.Should().BeFalse();
        errors.Should().ContainSingle()
            .Which.MemberNames.Should().Equal(nameof(UpdateQuoteRequest.Author));
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("", 0)]
    [InlineData("   ", 0)]
    [InlineData(null, 1001)]
    public void Validate_InvalidText_ReturnsTextError(string? text, int generatedLength)
    {
        // Arrange (generatedLength > 0 replaces the text with a value of that length)
        var request = new UpdateQuoteRequest
        {
            Author = "Valid author",
            Text = generatedLength > 0 ? new string('t', generatedLength) : text!
        };
        var errors = new List<ValidationResult>();

        // Act
        var isValid = Validator.TryValidateObject(
            request, new ValidationContext(request), errors, validateAllProperties: true);

        // Assert
        isValid.Should().BeFalse();
        errors.Should().ContainSingle()
            .Which.MemberNames.Should().Equal(nameof(UpdateQuoteRequest.Text));
    }
}
