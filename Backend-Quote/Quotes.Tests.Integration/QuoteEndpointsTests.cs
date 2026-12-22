using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Quotes.Tests.Integration.Infrastructure;

namespace Quotes.Tests.Integration;

[Collection(SqlServerCollection.Name)]
public class QuoteEndpointsTests(SqlServerContainerFixture sqlServer)
{
    // ---------- GET /api/quotes ----------

    [Fact]
    public async Task GetQuotes_EmptyDatabase_ReturnsEmptyFirstPage()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();

        // Act
        var response = await client.GetAsync("/api/quotes");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var page = (await response.Content.ReadFromJsonAsync<QuotePageDto>())!;
        page.Should().BeEquivalentTo(new { Page = 1, Size = 10, TotalCount = 0, TotalPages = 0 });
        page.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task GetQuotes_SecondPageOfThreeQuotes_ReturnsRemainingQuoteAndTotals()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();
        var token = (await client.LoginAsync(Accounts.Creator)).AccessToken;
        await client.CreateQuoteAsync(token, "Author 1", "Text 1");
        await client.CreateQuoteAsync(token, "Author 2", "Text 2");
        await client.CreateQuoteAsync(token, "Author 3", "Text 3");

        // Act
        var response = await client.GetAsync("/api/quotes?page=2&size=2");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var page = (await response.Content.ReadFromJsonAsync<QuotePageDto>())!;
        page.Should().BeEquivalentTo(new { Page = 2, Size = 2, TotalCount = 3, TotalPages = 2 });
        page.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task GetQuotes_InvalidPageAndSize_ReturnsValidationProblemDetails()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();

        // Act
        var response = await client.GetAsync("/api/quotes?page=0&size=101");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        var problem = (await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>())!;
        problem.Status.Should().Be(400);
        problem.Errors["page"].Should().Equal("Page must be at least 1.");
        problem.Errors["size"].Should().Equal("Size must be between 1 and 100.");
    }

    // ---------- GET /api/quotes/{id} ----------

    [Fact]
    public async Task GetQuoteById_ExistingQuote_ReturnsItWithoutAuthentication()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();
        var created = await client.CreateQuoteAsync(
            (await client.LoginAsync(Accounts.Creator)).AccessToken, "Grace Hopper", "Ships are safe in harbor.");

        // Act
        var response = await client.GetAsync($"/api/quotes/{created.Id}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<QuoteDto>())
            .Should().Be(new QuoteDto(created.Id, "Grace Hopper", "Ships are safe in harbor."));
        (await response.Content.ReadAsStringAsync()).Should().NotContain("createdBy");
    }

    [Fact]
    public async Task GetQuoteById_UnknownId_Returns404()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();

        // Act
        var response = await client.GetAsync($"/api/quotes/{Guid.NewGuid()}");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ---------- POST /api/quotes ----------

    [Fact]
    public async Task CreateQuote_CreatorWithWritePermission_Returns201AndPersistsTrimmedQuoteWithCreator()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();
        var token = (await client.LoginAsync(Accounts.Creator)).AccessToken;

        // Act
        var response = await client.SendAsync(HttpMethod.Post, "/api/quotes", token,
            new { author = "  Ada Lovelace  ", text = "  Imagination is the discovering faculty.  " });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = (await response.Content.ReadFromJsonAsync<QuoteDto>())!;
        response.Headers.Location!.ToString().Should().Be($"/api/quotes/{created.Id}");
        var stored = await factory.WithDbAsync(db => db.Quotes.AsNoTracking().SingleAsync());
        var creatorId = await factory.WithDbAsync(db => db.Users.Where(u => u.Email == Accounts.Creator)
            .Select(u => u.Id).SingleAsync());
        stored.Author.Should().Be("Ada Lovelace");
        stored.Text.Should().Be("Imagination is the discovering faculty.");
        stored.CreatedBy.Should().Be($"internal:{creatorId}");
        stored.CreatedAt.Should().Be(factory.Clock.UtcNow.UtcDateTime);
    }

    [Fact]
    public async Task CreateQuote_ReaderWithoutWritePermission_Returns403AndSavesNothing()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();
        var token = (await client.LoginAsync(Accounts.Reader)).AccessToken;

        // Act
        var response = await client.SendAsync(HttpMethod.Post, "/api/quotes", token,
            new { author = "Author", text = "Text" });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await factory.WithDbAsync(db => db.Quotes.CountAsync())).Should().Be(0);
    }

    [Theory]
    [InlineData("", "Text", 0, "Author", "Author must not be null, empty, or whitespace.")]
    [InlineData("Author", "   ", 0, "Text", "Text must not be null, empty, or whitespace.")]
    [InlineData(null, "Text", 201, "Author", "Author must contain no more than 200 characters.")]
    [InlineData("Author", null, 1001, "Text", "Text must contain no more than 1000 characters.")]
    public async Task CreateQuote_InvalidBody_Returns400ValidationProblemDetails(
        string? author, string? text, int generatedLength, string field, string message)
    {
        // Arrange (generatedLength > 0 replaces the null field with a value of that length)
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();
        var token = (await client.LoginAsync(Accounts.Creator)).AccessToken;
        author ??= new string('a', generatedLength);
        text ??= new string('t', generatedLength);

        // Act
        var response = await client.SendAsync(HttpMethod.Post, "/api/quotes", token, new { author, text });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        var problem = (await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>())!;
        problem.Status.Should().Be(400);
        problem.Title.Should().Be("One or more validation errors occurred.");
        problem.Errors.Should().ContainKey(field).WhoseValue.Should().Equal(message);
        (await factory.WithDbAsync(db => db.Quotes.CountAsync())).Should().Be(0);
    }

    // ---------- PUT /api/quotes/{id} ----------

    [Fact]
    public async Task UpdateQuote_OwnerWithValidBody_Returns200AndPersistsChange()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();
        var token = (await client.LoginAsync(Accounts.Creator)).AccessToken;
        var quote = await client.CreateQuoteAsync(token);

        // Act
        var response = await client.SendAsync(HttpMethod.Put, $"/api/quotes/{quote.Id}", token,
            new { author = "Updated author", text = "Updated text" });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetFromJsonAsync<QuoteDto>($"/api/quotes/{quote.Id}"))
            .Should().Be(new QuoteDto(quote.Id, "Updated author", "Updated text"));
    }

    [Fact]
    public async Task UpdateQuote_CreatorOnAdminsQuote_Returns403AndKeepsOriginal()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();
        var adminQuote = await client.CreateQuoteAsync(
            (await client.LoginAsync(Accounts.Admin)).AccessToken, "Original author", "Original text");
        var creatorToken = (await client.LoginAsync(Accounts.Creator)).AccessToken;

        // Act
        var response = await client.SendAsync(HttpMethod.Put, $"/api/quotes/{adminQuote.Id}",
            creatorToken, new { author = "Hijacked", text = "Hijacked" });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.GetFromJsonAsync<QuoteDto>($"/api/quotes/{adminQuote.Id}"))!
            .Author.Should().Be("Original author");
    }

    [Fact]
    public async Task UpdateQuote_InvalidBody_Returns400ValidationProblemDetailsAndKeepsOriginal()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();
        var token = (await client.LoginAsync(Accounts.Creator)).AccessToken;
        var quote = await client.CreateQuoteAsync(token, "Original author", "Original text");

        // Act
        var response = await client.SendAsync(HttpMethod.Put, $"/api/quotes/{quote.Id}", token,
            new { author = "  ", text = "Updated text" });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = (await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>())!;
        problem.Errors["Author"].Should().Equal("Author must not be null, empty, or whitespace.");
        (await client.GetFromJsonAsync<QuoteDto>($"/api/quotes/{quote.Id}"))
            .Should().Be(new QuoteDto(quote.Id, "Original author", "Original text"));
    }

    [Fact]
    public async Task UpdateQuote_UnknownId_Returns404()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();
        var token = (await client.LoginAsync(Accounts.Creator)).AccessToken;

        // Act
        var response = await client.SendAsync(HttpMethod.Put, $"/api/quotes/{Guid.NewGuid()}", token,
            new { author = "Author", text = "Text" });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ---------- DELETE /api/quotes/{id} ----------

    [Fact]
    public async Task DeleteQuote_Owner_Returns204ThenQuoteIsGoneButRowIsSoftDeleted()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();
        var token = (await client.LoginAsync(Accounts.Creator)).AccessToken;
        var quote = await client.CreateQuoteAsync(token);

        // Act
        var response = await client.SendAsync(HttpMethod.Delete, $"/api/quotes/{quote.Id}", token);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.GetAsync($"/api/quotes/{quote.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.SendAsync(HttpMethod.Delete, $"/api/quotes/{quote.Id}", token))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        var row = await factory.WithDbAsync(db => db.Quotes.AsNoTracking().SingleAsync());
        row.IsDeleted.Should().BeTrue();
    }

    [Fact]
    public async Task DeleteQuote_AdminOnCreatorsQuote_Returns204()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();
        var creatorQuote = await client.CreateQuoteAsync((await client.LoginAsync(Accounts.Creator)).AccessToken);
        var adminToken = (await client.LoginAsync(Accounts.Admin)).AccessToken;

        // Act
        var response = await client.SendAsync(HttpMethod.Delete, $"/api/quotes/{creatorQuote.Id}", adminToken);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData(Accounts.Reader, HttpStatusCode.Forbidden)]
    public async Task DeleteQuote_AnonymousOrReader_IsRejectedAndQuoteRemains(
        string? email, HttpStatusCode expected)
    {
        // Arrange
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();
        var quote = await client.CreateQuoteAsync((await client.LoginAsync(Accounts.Creator)).AccessToken);
        var token = email is null ? null : (await client.LoginAsync(email)).AccessToken;

        // Act
        var response = await client.SendAsync(HttpMethod.Delete, $"/api/quotes/{quote.Id}", token);

        // Assert
        response.StatusCode.Should().Be(expected);
        (await client.GetAsync($"/api/quotes/{quote.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
