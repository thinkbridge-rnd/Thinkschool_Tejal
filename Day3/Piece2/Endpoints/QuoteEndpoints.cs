
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Piece2.Authorization;
using Piece2.Commands;
using Piece2.Messaging;
using Piece2.Models;
using Piece2.Queries;
using Piece2.Repositories;
using Piece2.Services;

namespace Piece2.Endpoints;

public static class QuoteEndpoints
{
    public static IEndpointRouteBuilder MapQuoteEndpoints(
        this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/quotes");

        group.MapGet("/", GetQuotesPageAsync);

        // Same list, but only for signed-in users and applications with quotes.read.
        group.MapGet("/protected", GetQuotesPageAsync)
            .RequireAuthorization(Policies.QuotesProtectedRead);

        // Read side (CQRS): screen-specific Latest Quotes feed. Public, like the other GETs.
        group.MapGet("/latest", async (
            int? page,
            int? size,
            LatestQuotesQueryHandler handler,
            CancellationToken ct) =>
        {
            var query = new LatestQuotesQuery(
                page ?? LatestQuotesQuery.DefaultPage,
                size ?? LatestQuotesQuery.DefaultSize);

            var errors = query.Validate();

            if (errors.Count > 0)
                return Results.ValidationProblem(errors);

            return Results.Ok(await handler.HandleAsync(query, ct));
        });

        group.MapPost("/", async (
            CreateQuoteRequest request,
            ClaimsPrincipal user,
            CreateQuoteCommandHandler handler,
            IBackgroundTaskQueue backgroundTasks,
            // Null when Service Bus is not configured.
            [FromServices] IQuoteEventPublisher? eventPublisher,
            ILoggerFactory loggerFactory,
            CancellationToken ct) =>
        {
            var logger = loggerFactory.CreateLogger("Piece2.Endpoints.QuoteEndpoints");

            var result = await handler.HandleAsync(
                new CreateQuoteCommand(request.Author, request.Text), user, ct);

            switch (result)
            {
                case CreateQuoteResult.OwnerUnavailable:
                    return Results.Forbid();

                case CreateQuoteResult.Invalid invalid:
                    return Results.ValidationProblem(
                        GetCreationErrors(invalid.Error));

                case CreateQuoteResult.Created created:
                    var quote = created.Quote;

                    logger.LogInformation(
                        "Created quote {QuoteId} by {Author}",
                        quote.Id, quote.Author);

                    // The quote is already saved, so a client that disconnects now must not
                    // cancel this: the request's token is deliberately not used.
                    await backgroundTasks.EnqueueAsync(
                        CreateAuditTask(quote.Id, quote.Author), CancellationToken.None);

                    if (eventPublisher is not null)
                        await backgroundTasks.EnqueueAsync(
                            CreatePublishTask(quote.Id, quote.Author), CancellationToken.None);

                    return Results.Created(
                        $"/api/quotes/{quote.Id}", quote);

                default:
                    throw new InvalidOperationException(
                        $"Unexpected create quote result: {result.GetType().Name}.");
            }

        }).RequireAuthorization(Policies.QuotesWrite);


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

        group.MapPut("/{id:guid}", async (
            Guid id,
            UpdateQuoteRequest request,
            ClaimsPrincipal user,
            IAuthorizationService authorizationService,
            IQuoteRepositories repository,
            ILoggerFactory loggerFactory,
            CancellationToken ct) =>
        {
            var logger = loggerFactory.CreateLogger("Piece2.Endpoints.QuoteEndpoints");

            // 1. The quote must exist.
            var quote = await repository.GetByIdAsync(id, ct);

            if (quote is null)
                return Results.NotFound();

            // 2. The caller must own it, or be an admin.
            var authorization = await authorizationService.AuthorizeAsync(
                user, quote, Policies.QuoteOwnerOrAdmin);

            if (!authorization.Succeeded)
                return Results.Forbid();

            // 3. Same validation rules as create. Id and CreatedBy cannot change.
            var updateResult = quote.Update(request.Author, request.Text);

            if (updateResult is QuoteCreationResult.Failure failure)
                return Results.ValidationProblem(
                    GetCreationErrors(failure.Error));

            await repository.UpdateAsync(quote, ct);

            logger.LogInformation(
                "Updated quote {QuoteId}", quote.Id);

            return Results.Ok(quote);
        }).RequireAuthorization(Policies.QuotesWrite);

        group.MapDelete("/{id:guid}", async (
            Guid id,
            ClaimsPrincipal user,
            IAuthorizationService authorizationService,
            IQuoteRepositories repository,
            ILoggerFactory loggerFactory,
            CancellationToken ct) =>
        {
            var logger = loggerFactory.CreateLogger("Piece2.Endpoints.QuoteEndpoints");

            // 1. The quote must exist.
            var quote = await repository.GetByIdAsync(id, ct);

            if (quote is null)
                return Results.NotFound();

            // 2. The caller must own it, or be an admin.
            var authorization = await authorizationService.AuthorizeAsync(
                user, quote, Policies.QuoteOwnerOrAdmin);

            if (!authorization.Succeeded)
                return Results.Forbid();

            var deleted = await repository.DeleteAsync(id, ct);

            if (!deleted)
                return Results.NotFound();

            logger.LogInformation(
                "Deleted quote {QuoteId}", id);

            return Results.NoContent();
        }).RequireAuthorization(Policies.QuotesWrite);
        return app;
    }

    // Shared by GET /api/quotes (public) and GET /api/quotes/protected.
    private static async Task<IResult> GetQuotesPageAsync(
        int? page,
        int? size,
        IQuoteRepositories repository,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        var logger = loggerFactory.CreateLogger("Piece2.Endpoints.QuoteEndpoints");

        logger.LogInformation(
            "GET quotes request received with page {RequestedPage} and size {RequestedPageSize}",
            page, size);

        var currentPage = page ?? 1;
        var pageSize = size ?? 10;

        var errors = new Dictionary<string, string[]>();

        if (currentPage < 1)
            errors["page"] = ["Page must be at least 1."];

        if (pageSize < 1 || pageSize > 100)
            errors["size"] = ["Size must be between 1 and 100."];

        if (errors.Count > 0)
        {
            logger.LogWarning(
                "GET quotes request rejected: invalid paging page {Page}, size {PageSize}",
                currentPage, pageSize);

            return Results.ValidationProblem(errors);
        }

        var (items, totalCount) =
            await repository.GetPagedAsync(
                currentPage, pageSize, ct);

        logger.LogInformation(
            "Retrieved {ItemCount} of {TotalCount} quotes for page {Page}, size {PageSize}",
            items.Count, totalCount, currentPage, pageSize);

        var totalPages = (int)Math.Ceiling(
            (double)totalCount / pageSize);

        logger.LogInformation(
            "GET quotes request completed with status {StatusCode}, page {Page} of {TotalPages}",
            StatusCodes.Status200OK, currentPage, totalPages);

        return Results.Ok(new
        {
            page = currentPage,
            size = pageSize,
            totalCount,
            totalPages,
            items
        });
    }

    // Runs after the request, on the background worker. A separate static method, so the
    // delegate can capture only these two values and nothing from the request.
    private static Func<IServiceProvider, CancellationToken, Task> CreateAuditTask(
        Guid quoteId, string author) =>
        (services, _) =>
        {
            services.GetRequiredService<ILoggerFactory>()
                .CreateLogger("Piece2.Endpoints.QuoteEndpoints")
                .LogInformation(
                    "Audit: quote {QuoteId} was created with author {Author}",
                    quoteId, author);

            return Task.CompletedTask;
        };

    // Also runs on the background worker, which logs the exception when publishing fails.
    private static Func<IServiceProvider, CancellationToken, Task> CreatePublishTask(
        Guid quoteId, string author)
    {
        var message = QuoteCreatedMessage.Create(quoteId, author);

        return (services, ct) =>
            services.GetRequiredService<IQuoteEventPublisher>().PublishAsync(message, ct);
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

// Only Author and Text can be changed; Id comes from the route, CreatedBy never changes.
public class UpdateQuoteRequest
{
    [Required]
    [StringLength(200, MinimumLength = 1)]
    public string Author { get; set; } = string.Empty;

    [Required]
    [StringLength(1000, MinimumLength = 1)]
    public string Text { get; set; } = string.Empty;
}
