
using System.ComponentModel.DataAnnotations;
using Piece7.Models;
using Piece7.Repositories;

namespace Piece7.Endpoints;

public static class QuoteEndpoints
{
    public static IEndpointRouteBuilder MapQuoteEndpoints(
        this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/quotes");

        group.MapGet("/", async (
            int? page,
            int? size,
            IQuoteRepositories repository,
            ILoggerFactory loggerFactory,
            CancellationToken ct) =>
        {
            var logger = loggerFactory.CreateLogger("QuoteEndpoints");

            var currentPage = page ?? 1;
            var pageSize = size ?? 10;

            var errors = new Dictionary<string, string[]>();

            if (currentPage < 1)
                errors["page"] = ["Page must be at least 1."];

            if (pageSize < 1 || pageSize > 100)
                errors["size"] = ["Size must be between 1 and 100."];

            if (errors.Count > 0)
                return Results.ValidationProblem(errors);

            var (items, totalCount) =
                await repository.GetPagedAsync(
                    currentPage, pageSize, ct);

            logger.LogInformation(
                "Retrieved quotes for page {Page}, size {Size}",
                currentPage, pageSize);

            return Results.Ok(new
            {
                page = currentPage,
                size = pageSize,
                totalCount,
                totalPages = (int)Math.Ceiling(
                    (double)totalCount / pageSize),
                items
            });
        });

        group.MapPost("/", async (
            CreateQuoteRequest request,
            IQuoteRepositories repository,
            ILoggerFactory loggerFactory,
            CancellationToken ct) =>
        {
            var logger = loggerFactory.CreateLogger("QuoteEndpoints");

            var creationResult = Quote.Create(
                request.Author,
                request.Text);

            if (creationResult is QuoteCreationResult.Failure failure)
                return Results.ValidationProblem(
                    GetCreationErrors(failure.Error));

            var quote = ((QuoteCreationResult.Success)creationResult).Value;

            await repository.AddAsync(quote, ct);

            logger.LogInformation(
                "Created quote {QuoteId} by {Author}",
                quote.Id, quote.Author);

            return Results.Created(
                $"/api/quotes/{quote.Id}", quote);
        }).RequireAuthorization();


        group.MapGet("/{id:guid}", async (
            Guid id,
            IQuoteRepositories repository,
            CancellationToken ct) =>
        {
            var quote = await repository.GetByIdAsync(id, ct);

            return quote is null
                ? Results.NotFound()
                : Results.Ok(quote);
        });

        group.MapDelete("/{id:guid}", async (
            Guid id,
            IQuoteRepositories repository,
            ILoggerFactory loggerFactory,
            CancellationToken ct) =>
        {
            var logger = loggerFactory.CreateLogger("QuoteEndpoints");

            var deleted = await repository.DeleteAsync(id, ct);

            if (!deleted)
                return Results.NotFound();

            logger.LogInformation(
                "Deleted quote {QuoteId}", id);

            return Results.NoContent();
        }).RequireAuthorization();
        return app;
    }

    private static Dictionary<string, string[]> GetCreationErrors(
        QuoteCreationError error)
    {
        var (field, message) = error switch
        {
            QuoteCreationError.AuthorRequired =>
                ("Author", "Author must not be null, empty, or whitespace."),
            QuoteCreationError.AuthorTooLong =>
                ("Author", "Author must contain no more than 200 characters."),
            QuoteCreationError.TextRequired =>
                ("Text", "Text must not be null, empty, or whitespace."),
            QuoteCreationError.TextTooLong =>
                ("Text", "Text must contain no more than 1000 characters."),
            _ => throw new ArgumentOutOfRangeException(nameof(error), error, null)
        };

        return new Dictionary<string, string[]>
        {
            [field] = [message]
        };
    }
}

public class CreateQuoteRequest
{
    [Required]
    [StringLength(200, MinimumLength = 1)]
    public string Author { get; set; } = string.Empty;

    [Required]
    [StringLength(1000, MinimumLength = 1)]
    public string Text { get; set; } = string.Empty;
}
