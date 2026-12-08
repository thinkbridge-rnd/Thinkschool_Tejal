
using System.ComponentModel.DataAnnotations;
using QuotesApi.Models;
using QuotesApi.Repositories;

namespace QuotesApi.Endpoints;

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

            var errors = Validate(request);

            if (errors.Count > 0)
                return Results.ValidationProblem(errors);

            var quote = new Quote
            {
                Author = request.Author.Trim(),
                Text = request.Text.Trim()
            };

            await repository.AddAsync(quote, ct);

            logger.LogInformation(
                "Created quote {QuoteId} by {Author}",
                quote.Id, quote.Author);

            return Results.Created(
                $"/api/quotes/{quote.Id}", quote);
        });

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
        });

        return app;
    }

    private static Dictionary<string, string[]> Validate(
        CreateQuoteRequest request)
    {
        var results = new List<ValidationResult>();

        Validator.TryValidateObject(
            request,
            new ValidationContext(request),
            results,
            validateAllProperties: true);

        return results
            .SelectMany(r => r.MemberNames.Select(name =>
                (Name: name, Error: r.ErrorMessage ?? "Invalid value.")))
            .GroupBy(r => r.Name)
            .ToDictionary(
                g => g.Key,
                g => g.Select(r => r.Error).ToArray());
    }
}

public class CreateQuoteRequest
{
    [Required]
    [StringLength(100, MinimumLength = 1)]
    public string Author { get; set; } = string.Empty;

    [Required]
    [StringLength(1000, MinimumLength = 1)]
    public string Text { get; set; } = string.Empty;
}
