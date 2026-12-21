using System.Security.Claims;
using Piece2.Authorization;
using Piece2.Models;
using Piece2.Repositories;
using Piece2.Services;

namespace Piece2.Commands;

// Creates and stores a quote for the authenticated caller.
// The endpoint keeps HTTP concerns (status codes, problem details, Location);
// this handler decides what happened.
public sealed class CreateQuoteCommandHandler(
    CallerIdentity callerIdentity,
    IClock clock,
    IQuoteRepositories repository)
{
    public async Task<CreateQuoteResult> HandleAsync(
        CreateQuoteCommand command,
        ClaimsPrincipal user,
        CancellationToken ct)
    {
        // The creator always comes from the validated token, never from the command.
        var createdBy = callerIdentity.GetOwnerKey(user);

        if (createdBy is null)
            return new CreateQuoteResult.OwnerUnavailable();

        var creationResult = Quote.Create(
            command.Author,
            command.Text,
            createdBy,
            clock.UtcNow.UtcDateTime);

        if (creationResult is QuoteCreationResult.Failure failure)
            return new CreateQuoteResult.Invalid(failure.Error);

        var quote = ((QuoteCreationResult.Success)creationResult).Value;

        await repository.AddAsync(quote, ct);

        return new CreateQuoteResult.Created(quote);
    }
}

public abstract record CreateQuoteResult
{
    private CreateQuoteResult()
    {
    }

    // The quote was validated and saved.
    public sealed record Created(Quote Quote) : CreateQuoteResult;

    // Quote.Create rejected the values; nothing was saved.
    public sealed record Invalid(QuoteCreationError Error) : CreateQuoteResult;

    // The caller has no trusted identity to record as creator; nothing was saved.
    public sealed record OwnerUnavailable : CreateQuoteResult;
}
