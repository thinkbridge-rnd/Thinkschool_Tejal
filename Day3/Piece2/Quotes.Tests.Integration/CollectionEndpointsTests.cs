using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Quotes.Tests.Integration.Infrastructure;

namespace Quotes.Tests.Integration;

[Collection(SqlServerCollection.Name)]
public class CollectionEndpointsTests(SqlServerContainerFixture sqlServer)
{
    // ---------- POST /api/collections ----------

    [Fact]
    public async Task CreateCollection_Writer_Returns201AndCollectionCanBeRead()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();
        var token = (await client.LoginAsync(Accounts.Creator)).AccessToken;
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var creatorId = await factory.WithDbAsync(db => db.Users
            .Where(u => u.Email == Accounts.Creator).Select(u => u.Id).SingleAsync());

        // Act: no ownerId in the body; the owner comes from the token.
        var response = await client.SendAsync(HttpMethod.Post, "/api/collections", token,
            new { name = "  Favourites  " });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = (await response.Content.ReadFromJsonAsync<CollectionDto>())!;
        response.Headers.Location!.ToString().Should().Be($"/api/collections/{created.Id}");
        var read = (await client.GetFromJsonAsync<CollectionDto>($"/api/collections/{created.Id}"))!;
        read.Name.Should().Be("Favourites");
        read.OwnerId.Should().Be($"internal:{creatorId}");
        read.Items.Should().BeEmpty();
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData(Accounts.Reader, HttpStatusCode.Forbidden)]
    public async Task CreateCollection_AnonymousOrReader_IsRejected(string? email, HttpStatusCode expected)
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();
        var token = email is null ? null : (await client.LoginAsync(email)).AccessToken;

        // Act
        var response = await client.SendAsync(HttpMethod.Post, "/api/collections", token,
            new { name = "Favourites" });

        // Assert
        response.StatusCode.Should().Be(expected);
    }

    [Theory]
    [InlineData("  ", "Collection name must not be empty or whitespace.")]
    [InlineData("ab", "Collection name must contain between 3 and 80 characters.")]
    public async Task CreateCollection_InvalidName_Returns400ProblemDetails(string name, string detail)
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();
        var token = (await client.LoginAsync(Accounts.Creator)).AccessToken;

        // Act
        var response = await client.SendAsync(HttpMethod.Post, "/api/collections", token,
            new { name });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        var problem = (await response.Content.ReadFromJsonAsync<ProblemDetails>())!;
        problem.Status.Should().Be(400);
        problem.Title.Should().Be("Invalid collection name");
        problem.Detail.Should().Be(detail);
        problem.Instance.Should().Be("/api/collections");
    }

    // ---------- GET /api/collections/{id} ----------

    [Fact]
    public async Task GetCollection_UnknownId_Returns404()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();
        var token = (await client.LoginAsync(Accounts.Creator)).AccessToken;

        // Act
        var response = await client.SendAsync(HttpMethod.Get, $"/api/collections/{Guid.NewGuid()}", token);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task GetCollection_WithoutToken_Returns401()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();

        // Act
        var response = await client.GetAsync($"/api/collections/{Guid.NewGuid()}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task OtherUsersCollection_ReadAddAndRemove_Return404AndChangeNothing()
    {
        // Arrange: the creator owns a collection with one item; the admin (quotes.write + quotes.admin) is someone else.
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();
        var ownerToken = (await client.LoginAsync(Accounts.Creator)).AccessToken;
        var otherToken = (await client.LoginAsync(Accounts.Admin)).AccessToken;
        var quote = await client.CreateQuoteAsync(ownerToken);
        var otherQuote = await client.CreateQuoteAsync(ownerToken, text: "Another quote.");
        var collection = (await (await client.SendAsync(HttpMethod.Post, "/api/collections", ownerToken,
            new { name = "Favourites" })).Content.ReadFromJsonAsync<CollectionDto>())!;
        await client.SendAsync(HttpMethod.Post, $"/api/collections/{collection.Id}/items", ownerToken,
            new { quoteId = quote.Id });

        // Act
        var read = await client.SendAsync(HttpMethod.Get, $"/api/collections/{collection.Id}", otherToken);
        var add = await client.SendAsync(HttpMethod.Post, $"/api/collections/{collection.Id}/items", otherToken,
            new { quoteId = otherQuote.Id });
        var remove = await client.SendAsync(HttpMethod.Delete,
            $"/api/collections/{collection.Id}/items/{quote.Id}", otherToken);

        // Assert: same answer as a missing collection, and the owner's items are untouched.
        read.StatusCode.Should().Be(HttpStatusCode.NotFound);
        add.StatusCode.Should().Be(HttpStatusCode.NotFound);
        remove.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var ownerView = (await (await client.SendAsync(HttpMethod.Get, $"/api/collections/{collection.Id}", ownerToken))
            .Content.ReadFromJsonAsync<CollectionDto>())!;
        ownerView.Items.Select(item => item.QuoteId).Should().Equal(quote.Id);
    }

    // ---------- POST /api/collections/{id}/items ----------

    [Fact]
    public async Task AddItem_ExistingQuote_Returns204AndRecordsAddedAtFromFakeClock()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();
        var token = (await client.LoginAsync(Accounts.Creator)).AccessToken;
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var quote = await client.CreateQuoteAsync(token);
        var collection = (await (await client.SendAsync(HttpMethod.Post, "/api/collections", token,
            new { name = "Favourites" })).Content.ReadFromJsonAsync<CollectionDto>())!;
        factory.Clock.Advance(TimeSpan.FromHours(3) + TimeSpan.FromMinutes(25));
        var expectedAddedAt = factory.Clock.UtcNow;

        // Act
        var response = await client.SendAsync(HttpMethod.Post,
            $"/api/collections/{collection.Id}/items", token, new { quoteId = quote.Id });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var read = (await client.GetFromJsonAsync<CollectionDto>($"/api/collections/{collection.Id}"))!;
        read.Items.Should().ContainSingle()
            .Which.Should().Be(new CollectionItemDto(quote.Id, expectedAddedAt));
    }

    [Fact]
    public async Task AddItem_QuoteAlreadyInCollection_Returns409ProblemDetails()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();
        var token = (await client.LoginAsync(Accounts.Creator)).AccessToken;
        var quote = await client.CreateQuoteAsync(token);
        var collection = (await (await client.SendAsync(HttpMethod.Post, "/api/collections", token,
            new { name = "Favourites" })).Content.ReadFromJsonAsync<CollectionDto>())!;
        await client.SendAsync(HttpMethod.Post, $"/api/collections/{collection.Id}/items", token,
            new { quoteId = quote.Id });

        // Act
        var response = await client.SendAsync(HttpMethod.Post,
            $"/api/collections/{collection.Id}/items", token, new { quoteId = quote.Id });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        var problem = (await response.Content.ReadFromJsonAsync<ProblemDetails>())!;
        problem.Status.Should().Be(409);
        problem.Title.Should().Be("Duplicate collection item");
        problem.Detail.Should().Be($"Quote '{quote.Id}' is already in this collection.");
    }

    [Theory]
    [InlineData(true, false)]  // collection exists, quote does not
    [InlineData(false, true)]  // quote exists, collection does not
    public async Task AddItem_UnknownCollectionOrQuote_Returns404(bool collectionExists, bool quoteExists)
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();
        var token = (await client.LoginAsync(Accounts.Creator)).AccessToken;
        var quoteId = quoteExists ? (await client.CreateQuoteAsync(token)).Id : Guid.NewGuid();
        var collectionId = collectionExists
            ? (await (await client.SendAsync(HttpMethod.Post, "/api/collections", token,
                new { name = "Favourites" })).Content.ReadFromJsonAsync<CollectionDto>())!.Id
            : Guid.NewGuid();

        // Act
        var response = await client.SendAsync(HttpMethod.Post,
            $"/api/collections/{collectionId}/items", token, new { quoteId });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ---------- DELETE /api/collections/{id}/items/{quoteId} ----------

    [Fact]
    public async Task RemoveItem_ItemInCollection_Returns204AndCollectionIsEmpty()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();
        var token = (await client.LoginAsync(Accounts.Creator)).AccessToken;
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var quote = await client.CreateQuoteAsync(token);
        var collection = (await (await client.SendAsync(HttpMethod.Post, "/api/collections", token,
            new { name = "Favourites" })).Content.ReadFromJsonAsync<CollectionDto>())!;
        await client.SendAsync(HttpMethod.Post, $"/api/collections/{collection.Id}/items", token,
            new { quoteId = quote.Id });

        // Act
        var response = await client.SendAsync(HttpMethod.Delete,
            $"/api/collections/{collection.Id}/items/{quote.Id}", token);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.GetFromJsonAsync<CollectionDto>($"/api/collections/{collection.Id}"))!
            .Items.Should().BeEmpty();
    }

    [Fact]
    public async Task RemoveItem_QuoteNotInCollection_Returns404ProblemDetails()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();
        var token = (await client.LoginAsync(Accounts.Creator)).AccessToken;
        var collection = (await (await client.SendAsync(HttpMethod.Post, "/api/collections", token,
            new { name = "Favourites" })).Content.ReadFromJsonAsync<CollectionDto>())!;
        var missingQuoteId = Guid.NewGuid();

        // Act
        var response = await client.SendAsync(HttpMethod.Delete,
            $"/api/collections/{collection.Id}/items/{missingQuoteId}", token);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        var problem = (await response.Content.ReadFromJsonAsync<ProblemDetails>())!;
        problem.Status.Should().Be(404);
        problem.Title.Should().Be("Collection item not found");
        problem.Detail.Should().Be($"Quote '{missingQuoteId}' is not in this collection.");
    }

    [Fact]
    public async Task RemoveItem_WithoutToken_Returns401()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();

        // Act
        var response = await client.SendAsync(HttpMethod.Delete,
            $"/api/collections/{Guid.NewGuid()}/items/{Guid.NewGuid()}", accessToken: null);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
