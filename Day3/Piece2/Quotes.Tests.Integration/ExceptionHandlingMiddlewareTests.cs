using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Piece2.Models;
using Piece2.Repositories;
using Quotes.Tests.Integration.Infrastructure;

namespace Quotes.Tests.Integration;

// Error responses written by ExceptionHandlingMiddleware: status code, Content-Type and ProblemDetails body.
// The handled 400/404/409 domain errors are also checked in CollectionEndpointsTests.
[Collection(SqlServerCollection.Name)]
public class ExceptionHandlingMiddlewareTests(SqlServerContainerFixture sqlServer)
{
    [Theory]
    [InlineData("/api/quotes")]
    [InlineData("/api/quotes/3f2504e0-4f89-11d3-9a0c-0305e82c3301")]
    public async Task UnexpectedException_Returns500ProblemJsonWithoutLeakingExceptionDetails(string url)
    {
        // Arrange: the quote repository fails with an unexpected exception.
        await using var factory = new QuotesApiFactory(sqlServer, services =>
        {
            services.RemoveAll<IQuoteRepositories>();
            services.AddScoped<IQuoteRepositories, FailingQuoteRepository>();
        });
        using var client = factory.CreateClient();

        // Act
        var response = await client.GetAsync(url);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");

        var body = await response.Content.ReadAsStringAsync();
        body.Should().NotContain(FailingQuoteRepository.SecretMessage);
        body.Should().NotContain(nameof(InvalidOperationException));

        var problem = JsonSerializer.Deserialize<ProblemDetails>(body, JsonSerializerOptions.Web)!;
        problem.Status.Should().Be(500);
        problem.Title.Should().Be("An unexpected error occurred.");
        problem.Detail.Should().Be("The server could not process your request.");
        problem.Instance.Should().Be(url);
        problem.Extensions.Should().ContainKey("traceId")
            .WhoseValue!.ToString().Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task AddItem_CollectionAlreadyHasFiftyItems_Returns409ProblemJson()
    {
        // Arrange: a collection at the 50-item limit, and a real quote to add as the 51st.
        await using var factory = new QuotesApiFactory(sqlServer);
        using var client = factory.CreateClient();
        await factory.SeedUsersAsync();
        var token = (await client.LoginAsync(Accounts.Creator)).AccessToken;
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var quote = await client.CreateQuoteAsync(token);
        var collectionId = await factory.WithDbAsync(async db =>
        {
            // Owned by the creator, so the creator's add reaches the aggregate's limit check.
            var creatorId = await db.Users
                .Where(u => u.Email == Accounts.Creator).Select(u => u.Id).SingleAsync();
            var full = new Collection("Full collection", $"internal:{creatorId}");
            for (var i = 0; i < 50; i++)
                full.AddItem(Guid.NewGuid(), factory.Clock.UtcNow.UtcDateTime);
            db.Collections.Add(full);
            await db.SaveChangesAsync();
            return full.Id;
        });

        // Act
        var response = await client.SendAsync(HttpMethod.Post,
            $"/api/collections/{collectionId}/items", token, new { quoteId = quote.Id });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        var problem = (await response.Content.ReadFromJsonAsync<ProblemDetails>())!;
        problem.Status.Should().Be(409);
        problem.Title.Should().Be("Collection item limit exceeded");
        problem.Detail.Should().Be("A collection cannot contain more than 50 items.");
        problem.Instance.Should().Be($"/api/collections/{collectionId}/items");
        (await client.GetFromJsonAsync<CollectionDto>($"/api/collections/{collectionId}"))!
            .Items.Should().HaveCount(50);
    }
}
