using Piece2.Authorization;
using Piece2.Models;
using Piece2.Repositories;
using Piece2.Services;

namespace Piece2.Endpoints;

public static class CollectionEndpoints
{
    public static IEndpointRouteBuilder MapCollectionEndpoints(
        this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/collections");

        group.MapPost("/", async (
            CreateCollectionRequest request,
            ICollectionRepository repository,
            CancellationToken ct) =>
        {
            var collection = new Collection(request.Name, request.OwnerId);
            await repository.AddAsync(collection, ct);

            return Results.Created(
                $"/api/collections/{collection.Id}",
                ToResponse(collection));
        })
        .WithName("CreateCollection")
        .WithSummary("Create a collection")
        .WithDescription("Creates a collection owned by the supplied owner.")
        .Produces<CollectionResponse>(StatusCodes.Status201Created)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .RequireAuthorization(Policies.QuotesWrite);

        group.MapGet("/{id:guid}", async (
            Guid id,
            ICollectionRepository repository,
            CancellationToken ct) =>
        {
            var collection = await repository.GetByIdAsync(id, ct);

            return collection is null
                ? Results.NotFound()
                : Results.Ok(ToResponse(collection));
        })
        .WithName("GetCollectionById")
        .WithSummary("Get a collection by ID")
        .WithDescription("Returns a collection and its quote items.")
        .Produces<CollectionResponse>()
        .Produces(StatusCodes.Status404NotFound);

        group.MapPost("/{id:guid}/items", async (
            Guid id,
            AddCollectionItemRequest request,
            ICollectionRepository collectionRepository,
            IQuoteRepositories quoteRepository,
            IClock clock,
            CancellationToken ct) =>
        {
            var collection =
                await collectionRepository.GetByIdAsync(id, ct);

            if (collection is null)
                return Results.NotFound();

            var quote =
                await quoteRepository.GetByIdAsync(request.QuoteId, ct);

            if (quote is null)
                return Results.NotFound();

            collection.AddItem(request.QuoteId, clock.UtcNow.UtcDateTime);
            await collectionRepository.UpdateAsync(collection, ct);

            return Results.NoContent();
        })
        .WithName("AddCollectionItem")
        .WithSummary("Add a quote to a collection")
        .WithDescription("Adds an existing quote through the collection aggregate.")
        .Produces(StatusCodes.Status204NoContent)
        .Produces(StatusCodes.Status404NotFound)
        .ProducesProblem(StatusCodes.Status409Conflict)
        .RequireAuthorization(Policies.QuotesWrite);

        group.MapDelete("/{id:guid}/items/{quoteId:guid}", async (
            Guid id,
            Guid quoteId,
            ICollectionRepository repository,
            CancellationToken ct) =>
        {
            var collection = await repository.GetByIdAsync(id, ct);

            if (collection is null)
                return Results.NotFound();

            collection.RemoveItem(quoteId);
            await repository.UpdateAsync(collection, ct);

            return Results.NoContent();
        })
        .WithName("RemoveCollectionItem")
        .WithSummary("Remove a quote from a collection")
        .WithDescription("Removes a quote through the collection aggregate.")
        .Produces(StatusCodes.Status204NoContent)
        .Produces(StatusCodes.Status404NotFound)
        .RequireAuthorization(Policies.QuotesWrite);

        return app;
    }

    private static CollectionResponse ToResponse(Collection collection) =>
        new(
            collection.Id,
            collection.Name,
            collection.OwnerId,
            collection.Items
                .Select(item => new CollectionItemResponse(
                    item.QuoteId,
                    new DateTimeOffset(
                        DateTime.SpecifyKind(
                            item.AddedAt,
                            DateTimeKind.Utc))))
                .ToArray());
}

/// <summary>Payload for creating a collection.</summary>
public sealed record CreateCollectionRequest
{
    /// <summary>The collection name.</summary>
    public required string Name { get; init; }

    /// <summary>The ID of the collection owner.</summary>
    public required Guid OwnerId { get; init; }
}

/// <summary>Payload for adding an existing quote to a collection.</summary>
public sealed record AddCollectionItemRequest
{
    /// <summary>The ID of the quote to add.</summary>
    public required Guid QuoteId { get; init; }
}

/// <summary>A collection and its current quote items.</summary>
public sealed record CollectionResponse(
    Guid Id,
    string Name,
    Guid OwnerId,
    IReadOnlyList<CollectionItemResponse> Items);

/// <summary>A quote reference in a collection.</summary>
public sealed record CollectionItemResponse(
    Guid QuoteId,
    DateTimeOffset AddedAt);
