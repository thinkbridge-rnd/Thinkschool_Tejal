using Piece2.Authorization;
using Piece2.Models;
using Piece2.Repositories;
using Piece2.Services;
using System.Security.Claims;

namespace Piece2.Endpoints;

public static class CollectionEndpoints
{
    public static IEndpointRouteBuilder MapCollectionEndpoints(
        this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/collections");

        // Ownership: a collection belongs to the caller's owner key from CallerIdentity
        // ("internal:{sub}" or "entra:{oid}"). quotes.write only allows writing at all;
        // it never grants access to someone else's collection. A collection the caller
        // does not own answers 404, exactly like a missing one, so its existence is not revealed.

        group.MapPost("/", async (
            CreateCollectionRequest request,
            ClaimsPrincipal user,
            CallerIdentity callerIdentity,
            ICollectionRepository repository,
            CancellationToken ct) =>
        {
            // The owner always comes from the validated token, never from the request.
            var ownerKey = callerIdentity.GetOwnerKey(user);

            // Same rule as quote creation: a token without a trusted identity cannot own anything.
            if (ownerKey is null)
                return Results.Forbid();

            var collection = new Collection(request.Name, ownerKey);
            await repository.AddAsync(collection, ct);

            return Results.Created(
                $"/api/collections/{collection.Id}",
                ToResponse(collection));
        })
        .WithName("CreateCollection")
        .WithSummary("Create a collection")
        .WithDescription("Creates a collection owned by the authenticated caller.")
        .Produces<CollectionResponse>(StatusCodes.Status201Created)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status403Forbidden)
        .RequireAuthorization(Policies.QuotesWrite);

        group.MapGet("/{id:guid}", async (
            Guid id,
            ClaimsPrincipal user,
            CallerIdentity callerIdentity,
            ICollectionRepository repository,
            IQuoteRepositories quoteRepository,
            CancellationToken ct) =>
        {
            var collection = await repository.GetByIdAsync(id, ct);
            var Items=collection?.Items;
            
            var quoteIds=Items?.Select(item=>item.QuoteId)??[];
            
            var quotes=await quoteRepository.GetByIdsAsync(quoteIds, ct);

          

          


            return collection is null || !collection.IsOwnedBy(callerIdentity.GetOwnerKey(user))
                ? Results.NotFound()
                : Results.Ok( ToResponse(collection, quotes));
        })
        .WithName("GetCollectionById")
        .WithSummary("Get a collection by ID")
        .WithDescription("Returns one of the caller's collections and its quote items.")
        .Produces<CollectionResponse>()
        .Produces(StatusCodes.Status401Unauthorized)
        .Produces(StatusCodes.Status404NotFound)
        .RequireAuthorization();

        group.MapPost("/{id:guid}/items", async (
            Guid id,
            AddCollectionItemRequest request,
            ClaimsPrincipal user,
            CallerIdentity callerIdentity,
            ICollectionRepository collectionRepository,
            IQuoteRepositories quoteRepository,
            IClock clock,
            CancellationToken ct) =>
        {
            var collection =
                await collectionRepository.GetByIdAsync(id, ct);

            if (collection is null || !collection.IsOwnedBy(callerIdentity.GetOwnerKey(user)))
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
            ClaimsPrincipal user,
            CallerIdentity callerIdentity,
            ICollectionRepository repository,
            CancellationToken ct) =>
        {
            var collection = await repository.GetByIdAsync(id, ct);

            if (collection is null || !collection.IsOwnedBy(callerIdentity.GetOwnerKey(user)))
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

    private static CollectionResponse ToResponse(Collection collection, List<Quote>? quote=null) =>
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
                            DateTimeKind.Utc)),
                            quote?.FirstOrDefault(q => q.Id == item.QuoteId)
                            ))
                .ToArray());
}

/// <summary>Payload for creating a collection.</summary>
public sealed record CreateCollectionRequest
{
    /// <summary>The collection name.</summary>
    public required string Name { get; init; }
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
    string OwnerId,
    IReadOnlyList<CollectionItemResponse> Items);

/// <summary>A quote reference in a collection.</summary>
public sealed record CollectionItemResponse(
    Guid QuoteId,
    DateTimeOffset AddedAt,
    Quote? Quote
    );
