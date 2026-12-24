using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using FluentAssertions;

namespace Quotes.Tests.Integration.Infrastructure;

// Seeded accounts from DevelopmentUserSeeder.
public static class Accounts
{
    public const string Password = "Test@12345";
    public const string Reader = "reader@piece2.local";   // no permissions
    public const string Creator = "creator@piece2.local"; // quotes.write
    public const string Admin = "admin@piece2.local";     // quotes.write + quotes.admin
}

public sealed record TokenResponse(
    [property: JsonPropertyName("access_token")] string AccessToken,
    [property: JsonPropertyName("refresh_token")] string RefreshToken,
    [property: JsonPropertyName("expires_in")] int ExpiresIn);

public sealed record QuoteDto(Guid Id, string Author, string Text);

public sealed record QuotePageDto(int Page, int Size, int TotalCount, int TotalPages, List<QuoteDto> Items);

public sealed record CollectionItemDto(Guid QuoteId, DateTimeOffset AddedAt);

public sealed record CollectionDto(Guid Id, string Name, string OwnerId, List<CollectionItemDto> Items);

public static class ApiClientExtensions
{
    public static async Task<TokenResponse> LoginAsync(this HttpClient client, string email)
    {
        var response = await client.PostAsJsonAsync(
            "/api/auth/login", new { email, password = Accounts.Password });
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<TokenResponse>())!;
    }

    public static Task<HttpResponseMessage> SendAsync(
        this HttpClient client, HttpMethod method, string url, string? accessToken, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);

        if (accessToken is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        if (body is not null)
            request.Content = JsonContent.Create(body);

        return client.SendAsync(request);
    }

    public static async Task<QuoteDto> CreateQuoteAsync(
        this HttpClient client, string accessToken, string author = "Ada Lovelace", string text = "Imagination is the discovering faculty.")
    {
        var response = await client.SendAsync(
            HttpMethod.Post, "/api/quotes", accessToken, new { author, text });
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<QuoteDto>())!;
    }
}
