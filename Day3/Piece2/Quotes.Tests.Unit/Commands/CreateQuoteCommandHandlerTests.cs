using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using NSubstitute;
using Piece2.Authorization;
using Piece2.Commands;
using Piece2.Messaging;
using Piece2.Models;
using Piece2.Outbox;
using Piece2.Repositories;
using Piece2.Services;

namespace Quotes.Tests.Unit.Commands;

public class CreateQuoteCommandHandlerTests
{
    private const string InternalIssuer = "Piece2";

    // Non-UTC offset on purpose: the stored CreatedAt must be the UTC instant.
    private static readonly DateTimeOffset Now =
        new(2026, 12, 14, 9, 30, 15, 123, TimeSpan.FromHours(5.5));

    private readonly CallerIdentity _callerIdentity = new(InternalIssuer, []);
    private readonly IClock _clock = Substitute.For<IClock>();
    private readonly IQuoteRepositories _repository = Substitute.For<IQuoteRepositories>();

    public CreateQuoteCommandHandlerTests()
    {
        _clock.UtcNow.Returns(Now);
        _repository.AddAsync(
                Arg.Any<Quote>(), Arg.Any<OutboxMessage>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<Quote>());
    }

    private CreateQuoteCommandHandler CreateHandler() =>
        new(_callerIdentity, _clock, _repository);

    private static ClaimsPrincipal InternalUser(string subject) =>
        new(new ClaimsIdentity(
            [new Claim("sub", subject, ClaimValueTypes.String, InternalIssuer)],
            authenticationType: "Test"));

    [Fact]
    public async Task HandleAsync_ValidCommand_SavesTrimmedQuoteWithCreatorAndUtcTime()
    {
        // Arrange
        var subject = Guid.NewGuid().ToString();
        using var cts = new CancellationTokenSource();

        // Act
        var result = await CreateHandler().HandleAsync(
            new CreateQuoteCommand("  Ada Lovelace  ", "  Imagination is the discovering faculty.  "),
            InternalUser(subject),
            cts.Token);

        // Assert
        var quote = result.Should().BeOfType<CreateQuoteResult.Created>().Subject.Quote;
        quote.Id.Should().NotBe(Guid.Empty);
        quote.Author.Should().Be("Ada Lovelace");
        quote.Text.Should().Be("Imagination is the discovering faculty.");
        quote.CreatedBy.Should().Be($"internal:{subject}");
        quote.CreatedAt.Should().Be(new DateTime(2026, 12, 14, 4, 0, 15, 123, DateTimeKind.Utc));
        await _repository.Received(1).AddAsync(quote, Arg.Any<OutboxMessage>(), cts.Token);
    }

    [Fact]
    public async Task HandleAsync_ValidCommand_SavesAnUnsentQuoteCreatedOutboxMessageWithTheQuote()
    {
        // Arrange
        OutboxMessage? saved = null;
        await _repository.AddAsync(
            Arg.Any<Quote>(), Arg.Do<OutboxMessage>(message => saved = message), Arg.Any<CancellationToken>());

        // Act
        var result = await CreateHandler().HandleAsync(
            new CreateQuoteCommand("  Ada Lovelace  ", "Text"), InternalUser("user-1"), CancellationToken.None);

        // Assert
        var quote = result.Should().BeOfType<CreateQuoteResult.Created>().Subject.Quote;
        saved.Should().NotBeNull();
        saved!.Id.Should().NotBe(Guid.Empty).And.NotBe(quote.Id);
        saved.Type.Should().Be("QuoteCreated");
        saved.CreatedAt.Should().Be(new DateTime(2026, 12, 14, 4, 0, 15, 123, DateTimeKind.Utc));
        saved.CreatedAt.Kind.Should().Be(DateTimeKind.Utc);
        saved.SentAt.Should().BeNull();
        JsonSerializer.Deserialize<QuoteCreatedMessage>(saved.Payload).Should().Be(
            new QuoteCreatedMessage($"quote-created:{quote.Id}", quote.Id, "Ada Lovelace"));
    }

    [Theory]
    [InlineData("", "Text", QuoteCreationError.AuthorRequired)]
    [InlineData("Author", "   ", QuoteCreationError.TextRequired)]
    [InlineData(null, "Text", QuoteCreationError.AuthorRequired)]
    [InlineData("Author", null, QuoteCreationError.TextRequired)]
    public async Task HandleAsync_InvalidValues_ReturnsInvalidAndSavesNothing(
        string? author, string? text, QuoteCreationError expected)
    {
        // Act
        var result = await CreateHandler().HandleAsync(
            new CreateQuoteCommand(author, text), InternalUser("user-1"), CancellationToken.None);

        // Assert
        result.Should().Be(new CreateQuoteResult.Invalid(expected));
        await _repository.DidNotReceiveWithAnyArgs().AddAsync(default!, default!, default);
    }

    [Theory]
    [InlineData(201, 1, QuoteCreationError.AuthorTooLong)]
    [InlineData(1, 1001, QuoteCreationError.TextTooLong)]
    public async Task HandleAsync_ValuesTooLong_ReturnsInvalidAndSavesNothing(
        int authorLength, int textLength, QuoteCreationError expected)
    {
        // Act
        var result = await CreateHandler().HandleAsync(
            new CreateQuoteCommand(new string('a', authorLength), new string('t', textLength)),
            InternalUser("user-1"),
            CancellationToken.None);

        // Assert
        result.Should().Be(new CreateQuoteResult.Invalid(expected));
        await _repository.DidNotReceiveWithAnyArgs().AddAsync(default!, default!, default);
    }

    [Fact]
    public async Task HandleAsync_CallerWithoutTrustedIdentity_ReturnsOwnerUnavailableAndSavesNothing()
    {
        // Arrange: a "sub" claim from an unknown issuer is not a trusted identity.
        var user = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("sub", "user-1", ClaimValueTypes.String, "SomeOtherIssuer")],
            authenticationType: "Test"));

        // Act
        var result = await CreateHandler().HandleAsync(
            new CreateQuoteCommand("Author", "Text"), user, CancellationToken.None);

        // Assert
        result.Should().BeOfType<CreateQuoteResult.OwnerUnavailable>();
        await _repository.DidNotReceiveWithAnyArgs().AddAsync(default!, default!, default);
    }

    [Fact]
    public async Task HandleAsync_NoIdentityAndInvalidValues_ReportsOwnerUnavailableFirst()
    {
        // Same order as before the handler existed: the 403 check runs before validation.
        var result = await CreateHandler().HandleAsync(
            new CreateQuoteCommand("", ""), new ClaimsPrincipal(new ClaimsIdentity()), CancellationToken.None);

        result.Should().BeOfType<CreateQuoteResult.OwnerUnavailable>();
        await _repository.DidNotReceiveWithAnyArgs().AddAsync(default!, default!, default);
    }

    [Fact]
    public async Task HandleAsync_RepositoryFails_PropagatesException()
    {
        // Arrange: failures are left to ExceptionHandlingMiddleware, as before.
        _repository.AddAsync(
                Arg.Any<Quote>(), Arg.Any<OutboxMessage>(), Arg.Any<CancellationToken>())
            .Returns<Task<Quote>>(_ => throw new InvalidOperationException("database down"));

        // Act
        var act = () => CreateHandler().HandleAsync(
            new CreateQuoteCommand("Author", "Text"), InternalUser("user-1"), CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("database down");
    }
}
