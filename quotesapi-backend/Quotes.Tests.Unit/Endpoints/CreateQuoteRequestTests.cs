using System.ComponentModel.DataAnnotations;
using FluentAssertions;
using Piece2.Endpoints;

namespace Quotes.Tests.Unit.Endpoints;

// The [Required] and [StringLength] rules declared on CreateQuoteRequest,
// evaluated with the standard DataAnnotations validator.
public class CreateQuoteRequestTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(200, 1000)]
    public void Validate_AuthorAndTextWithinLimits_ReturnsNoErrors(int authorLength, int textLength)
    {
        // Arrange
        var request = new CreateQuoteRequest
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
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_MissingAuthor_ReturnsAuthorError(string? author)
    {
        // Arrange
        var request = new CreateQuoteRequest { Author = author!, Text = "Valid text" };
        var errors = new List<ValidationResult>();

        // Act
        var isValid = Validator.TryValidateObject(
            request, new ValidationContext(request), errors, validateAllProperties: true);

        // Assert
        isValid.Should().BeFalse();
        errors.Should().ContainSingle()
            .Which.MemberNames.Should().Equal(nameof(CreateQuoteRequest.Author));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_MissingText_ReturnsTextError(string? text)
    {
        // Arrange
        var request = new CreateQuoteRequest { Author = "Valid author", Text = text! };
        var errors = new List<ValidationResult>();

        // Act
        var isValid = Validator.TryValidateObject(
            request, new ValidationContext(request), errors, validateAllProperties: true);

        // Assert
        isValid.Should().BeFalse();
        errors.Should().ContainSingle()
            .Which.MemberNames.Should().Equal(nameof(CreateQuoteRequest.Text));
    }

    [Fact]
    public void Validate_AuthorOver200Characters_ReturnsAuthorError()
    {
        // Arrange
        var request = new CreateQuoteRequest { Author = new string('a', 201), Text = "Valid text" };
        var errors = new List<ValidationResult>();

        // Act
        var isValid = Validator.TryValidateObject(
            request, new ValidationContext(request), errors, validateAllProperties: true);

        // Assert
        isValid.Should().BeFalse();
        errors.Should().ContainSingle()
            .Which.MemberNames.Should().Equal(nameof(CreateQuoteRequest.Author));
    }

    [Fact]
    public void Validate_TextOver1000Characters_ReturnsTextError()
    {
        // Arrange
        var request = new CreateQuoteRequest { Author = "Valid author", Text = new string('t', 1001) };
        var errors = new List<ValidationResult>();

        // Act
        var isValid = Validator.TryValidateObject(
            request, new ValidationContext(request), errors, validateAllProperties: true);

        // Assert
        isValid.Should().BeFalse();
        errors.Should().ContainSingle()
            .Which.MemberNames.Should().Equal(nameof(CreateQuoteRequest.Text));
    }

    [Fact]
    public void Validate_AuthorAndTextBothInvalid_ReturnsAnErrorForEach()
    {
        // Arrange
        var request = new CreateQuoteRequest { Author = "", Text = new string('t', 1001) };
        var errors = new List<ValidationResult>();

        // Act
        var isValid = Validator.TryValidateObject(
            request, new ValidationContext(request), errors, validateAllProperties: true);

        // Assert
        isValid.Should().BeFalse();
        errors.SelectMany(e => e.MemberNames).Should().BeEquivalentTo(
            nameof(CreateQuoteRequest.Author), nameof(CreateQuoteRequest.Text));
    }

    [Fact]
    public void Validate_AuthorWithinLimitOnlyAfterTrimming_ReturnsAuthorError()
    {
        // Arrange: unlike Quote.Create, [StringLength] measures the untrimmed value.
        var request = new CreateQuoteRequest
        {
            Author = $" {new string('a', 200)} ",
            Text = "Valid text"
        };
        var errors = new List<ValidationResult>();

        // Act
        var isValid = Validator.TryValidateObject(
            request, new ValidationContext(request), errors, validateAllProperties: true);

        // Assert
        isValid.Should().BeFalse();
        errors.Should().ContainSingle()
            .Which.MemberNames.Should().Equal(nameof(CreateQuoteRequest.Author));
    }
}
