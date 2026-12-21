using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Piece2.Data;
using Piece2.Models;
using Piece2.Services;

namespace Tests.Integration;

// End-to-end HTTP tests through the real authentication + authorization pipeline.
public sealed class QuoteEndpointAuthorizationTests : IAsyncLifetime
{
    private const string Password = "Test@12345";
    private const string Reader = "reader@piece2.local";
    private const string Creator = "creator@piece2.local";
    private const string Admin = "admin@piece2.local";
    private const string OtherCreator = "other-creator@piece2.test";

    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"piece2-endpoints-{Guid.NewGuid():N}.db");

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    private string _readerToken = null!;
    private string _creatorToken = null!;
    private string _otherCreatorToken = null!;
    private string _adminToken = null!;

    // The per-run signing key, kept so tests can mint otherwise-valid tokens (e.g. expired ones).
    private readonly byte[] _signingKey = RandomNumberGenerator.GetBytes(32);

    // Fixed clock, so tests can assert exact CreatedAt values. It starts at the real
    // current time (to the second) because IClock also stamps JWTs, and the JwtBearer
    // handler validates their lifetime against the system clock.
    private readonly SettableClock _clock = new(
        DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()));

    public async Task InitializeAsync()
    {
        var secretKey = Convert.ToBase64String(_signingKey);

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Testing");
            b.UseSetting("Jwt:SecretKey", secretKey);
            b.UseSetting("ConnectionStrings:Quotes", $"Data Source={_dbPath}");
            b.ConfigureTestServices(services =>
            {
                services.RemoveAll<IClock>();
                services.AddSingleton<IClock>(_clock);
            });
        });

        _client = _factory.CreateClient();

        await WithDb(async db =>
        {
            await DevelopmentUserSeeder.SeedAsync(db);

            // A second creator, so "another user's quote" is a different creator's quote.
            var other = new User(OtherCreator, BCrypt.Net.BCrypt.HashPassword(Password));
            other.GrantPermission(Permissions.QuotesWrite);
            db.Users.Add(other);
            await db.SaveChangesAsync();
        });

        _readerToken = await Login(Reader);
        _creatorToken = await Login(Creator);
        _otherCreatorToken = await Login(OtherCreator);
        _adminToken = await Login(Admin);
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
    }

    // ---------- GET stays public; everyone sees every quote ----------

    [Fact]
    public async Task Get_IsPublic_AndEveryoneSeesAllQuotes()
    {
        var creatorQuote = await CreateQuote(_creatorToken);
        var otherQuote = await CreateQuote(_otherCreatorToken);
        var legacyQuote = await CreateLegacyQuote();
        Guid[] all = [creatorQuote, otherQuote, legacyQuote];

        foreach (var token in new string?[] { null, _readerToken, _creatorToken, _adminToken })
        {
            var list = await Send(HttpMethod.Get, "/api/quotes?page=1&size=100", token);
            list.StatusCode.Should().Be(HttpStatusCode.OK);

            var ids = (await list.Content.ReadFromJsonAsync<QuotePage>())!
                .Items.Select(q => q.Id);
            ids.Should().Contain(all);

            foreach (var id in all)
                (await Send(HttpMethod.Get, $"/api/quotes/{id}", token))
                    .StatusCode.Should().Be(HttpStatusCode.OK);
        }
    }

    // ---------- POST ----------

    [Fact]
    public async Task Post_Anonymous_Returns401()
    {
        (await Send(HttpMethod.Post, "/api/quotes", null, NewQuoteBody()))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Post_Reader_Returns403()
    {
        (await Send(HttpMethod.Post, "/api/quotes", _readerToken, NewQuoteBody()))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData(Creator)]
    [InlineData(Admin)]
    public async Task Post_WriterOrAdmin_Returns201_AndRecordsCallerAsCreator(string email)
    {
        var token = email == Creator ? _creatorToken : _adminToken;

        var response = await Send(HttpMethod.Post, "/api/quotes", token, NewQuoteBody());

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var id = (await response.Content.ReadFromJsonAsync<QuoteDto>())!.Id;
        response.Headers.Location!.ToString().Should().Be($"/api/quotes/{id}");
        (await StoredCreatedBy(id)).Should().Be(await OwnerKey(email));
    }

    [Fact]
    public async Task Post_StoresCreatedAtFromClockInUtc()
    {
        var expected = new DateTimeOffset(2026, 12, 14, 9, 30, 15, 123, TimeSpan.FromHours(5.5));
        _clock.Set(expected); // non-UTC offset: the stored value must be the UTC instant

        var response = await Send(HttpMethod.Post, "/api/quotes", _creatorToken, NewQuoteBody());

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var id = (await response.Content.ReadFromJsonAsync<QuoteDto>())!.Id;
        (await StoredCreatedAt(id)).Should().Be(new DateTime(2026, 12, 14, 4, 0, 15, 123));
    }

    [Fact]
    public async Task Post_IgnoresCreatedByInRequestBody()
    {
        var body = new
        {
            author = "Author",
            text = "Text",
            createdBy = "internal:someone-else"
        };

        var response = await Send(HttpMethod.Post, "/api/quotes", _creatorToken, body);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var id = (await response.Content.ReadFromJsonAsync<QuoteDto>())!.Id;
        (await StoredCreatedBy(id)).Should().Be(await OwnerKey(Creator));
    }

    [Fact]
    public async Task Post_InvalidBody_StillReturnsValidationProblem()
    {
        var response = await Send(HttpMethod.Post, "/api/quotes", _creatorToken,
            new { author = "  ", text = "Text" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("Author");
    }

    [Fact]
    public async Task Post_WriteTokenWithoutOwnerIdentity_Returns403_AndSavesNothing()
    {
        // Valid signature and quotes.write, but no "sub": there is no creator to record.
        var token = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().WriteToken(
            new System.IdentityModel.Tokens.Jwt.JwtSecurityToken(
                issuer: "Piece2",
                audience: "QuotesApi",
                claims: [new System.Security.Claims.Claim("scope", "quotes.write")],
                notBefore: DateTime.UtcNow.AddMinutes(-1),
                expires: DateTime.UtcNow.AddMinutes(5),
                signingCredentials: new Microsoft.IdentityModel.Tokens.SigningCredentials(
                    new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(_signingKey),
                    Microsoft.IdentityModel.Tokens.SecurityAlgorithms.HmacSha256)));

        var before = await QuoteCount();

        // An invalid body still gets 403: the identity check runs before validation.
        (await Send(HttpMethod.Post, "/api/quotes", token, NewQuoteBody()))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Send(HttpMethod.Post, "/api/quotes", token, new { author = "", text = "" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await QuoteCount()).Should().Be(before);
    }

    [Fact]
    public async Task Post_ResponseBody_KeepsQuoteJsonContract()
    {
        var expectedCreatedAt = new DateTimeOffset(2026, 12, 14, 4, 0, 15, 123, TimeSpan.Zero);
        _clock.Set(expectedCreatedAt);

        var response = await Send(HttpMethod.Post, "/api/quotes", _creatorToken,
            new { author = "  Ada Lovelace  ", text = "  Imagination is the discovering faculty.  " });

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/json");

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var body = json.RootElement;

        // The full entity shape the endpoint has always returned; createdBy stays hidden.
        body.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(
            "id", "author", "text", "isDeleted", "createdAt", "tag", "category");

        var id = body.GetProperty("id").GetGuid();
        response.Headers.Location!.ToString().Should().Be($"/api/quotes/{id}");
        body.GetProperty("author").GetString().Should().Be("Ada Lovelace");
        body.GetProperty("text").GetString().Should().Be("Imagination is the discovering faculty.");
        body.GetProperty("isDeleted").GetBoolean().Should().BeFalse();
        body.GetProperty("createdAt").GetDateTimeOffset().Should().Be(expectedCreatedAt);
        body.GetProperty("tag").ValueKind.Should().Be(JsonValueKind.Null);
        body.GetProperty("category").ValueKind.Should().Be(JsonValueKind.Null);
    }

    // ---------- PUT ----------

    [Fact]
    public async Task Put_Anonymous_Returns401()
    {
        var id = await CreateQuote(_creatorToken);

        (await Send(HttpMethod.Put, $"/api/quotes/{id}", null, UpdateBody()))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Put_Reader_Returns403()
    {
        var id = await CreateQuote(_creatorToken);

        (await Send(HttpMethod.Put, $"/api/quotes/{id}", _readerToken, UpdateBody()))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Put_CreatorOwnQuote_Returns200_UpdatesValues_KeepsCreator()
    {
        var id = await CreateQuote(_creatorToken);

        var response = await Send(HttpMethod.Put, $"/api/quotes/{id}", _creatorToken,
            new { author = "  New author  ", text = "  New text  " });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await response.Content.ReadAsStringAsync();
        var dto = JsonSerializer.Deserialize<QuoteDto>(json, JsonOptions)!;
        dto.Id.Should().Be(id);
        dto.Author.Should().Be("New author");
        dto.Text.Should().Be("New text");
        json.Should().NotContainEquivalentOf("createdBy");

        (await StoredCreatedBy(id)).Should().Be(await OwnerKey(Creator));
    }

    [Fact]
    public async Task Put_CreatorOnAnotherUsersQuote_Returns403_AndChangesNothing()
    {
        var id = await CreateQuote(_otherCreatorToken);

        (await Send(HttpMethod.Put, $"/api/quotes/{id}", _creatorToken, UpdateBody()))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var stored = await GetQuote(id);
        stored.Author.Should().Be("Original author");
        stored.Text.Should().Be("Original text");
    }

    [Fact]
    public async Task Put_CreatorOnLegacyQuote_Returns403()
    {
        var id = await CreateLegacyQuote();

        (await Send(HttpMethod.Put, $"/api/quotes/{id}", _creatorToken, UpdateBody()))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Put_AdminOnAnotherUsersAndLegacyQuote_Returns200()
    {
        var othersQuote = await CreateQuote(_otherCreatorToken);
        var legacyQuote = await CreateLegacyQuote();

        (await Send(HttpMethod.Put, $"/api/quotes/{othersQuote}", _adminToken, UpdateBody()))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await Send(HttpMethod.Put, $"/api/quotes/{legacyQuote}", _adminToken, UpdateBody()))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // The admin edited it, but the original creator is kept.
        (await StoredCreatedBy(othersQuote)).Should().Be(await OwnerKey(OtherCreator));
        (await StoredCreatedBy(legacyQuote)).Should().BeNull();
    }

    [Fact]
    public async Task Put_MissingQuote_Returns404()
    {
        (await Send(HttpMethod.Put, $"/api/quotes/{Guid.NewGuid()}", _creatorToken, UpdateBody()))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Put_InvalidBody_ReturnsValidationProblem()
    {
        var id = await CreateQuote(_creatorToken);

        var response = await Send(HttpMethod.Put, $"/api/quotes/{id}", _creatorToken,
            new { author = "Author", text = new string('x', 1001) });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("Text");
        (await GetQuote(id)).Text.Should().Be("Original text");
    }

    [Fact]
    public async Task Put_BodyCannotChangeIdOrCreatedBy()
    {
        var id = await CreateQuote(_creatorToken);

        var response = await Send(HttpMethod.Put, $"/api/quotes/{id}", _creatorToken, new
        {
            id = Guid.NewGuid(),
            author = "New author",
            text = "New text",
            createdBy = "internal:someone-else"
        });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await GetQuote(id)).Author.Should().Be("New author");
        (await StoredCreatedBy(id)).Should().Be(await OwnerKey(Creator));
    }

    [Fact]
    public async Task Put_DoesNotChangeCreatedAt()
    {
        var id = await CreateQuote(_creatorToken);
        var createdAt = _clock.UtcNow.UtcDateTime;
        _clock.Set(_clock.UtcNow.AddMinutes(5)); // a later "now" must not leak into the quote

        var response = await Send(HttpMethod.Put, $"/api/quotes/{id}", _creatorToken, UpdateBody());

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await StoredCreatedAt(id)).Should().Be(createdAt);
    }

    // ---------- DELETE ----------

    [Fact]
    public async Task Delete_Anonymous_Returns401()
    {
        var id = await CreateQuote(_creatorToken);

        (await Send(HttpMethod.Delete, $"/api/quotes/{id}", null))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Delete_Reader_Returns403()
    {
        var id = await CreateQuote(_creatorToken);

        (await Send(HttpMethod.Delete, $"/api/quotes/{id}", _readerToken))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Delete_CreatorOwnQuote_Returns204_ThenQuoteIsGone()
    {
        var id = await CreateQuote(_creatorToken);

        (await Send(HttpMethod.Delete, $"/api/quotes/{id}", _creatorToken))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Send(HttpMethod.Get, $"/api/quotes/{id}", null))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Delete_CreatorOnAnotherUsersQuote_Returns403_AndQuoteRemains()
    {
        var id = await CreateQuote(_otherCreatorToken);

        (await Send(HttpMethod.Delete, $"/api/quotes/{id}", _creatorToken))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Send(HttpMethod.Get, $"/api/quotes/{id}", null))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Delete_CreatorOnLegacyQuote_Returns403()
    {
        var id = await CreateLegacyQuote();

        (await Send(HttpMethod.Delete, $"/api/quotes/{id}", _creatorToken))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Delete_AdminOnAnotherUsersAndLegacyQuote_Returns204()
    {
        var othersQuote = await CreateQuote(_otherCreatorToken);
        var legacyQuote = await CreateLegacyQuote();

        (await Send(HttpMethod.Delete, $"/api/quotes/{othersQuote}", _adminToken))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Send(HttpMethod.Delete, $"/api/quotes/{legacyQuote}", _adminToken))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Delete_MissingOrAlreadyDeletedQuote_Returns404()
    {
        var id = await CreateQuote(_creatorToken);
        await Send(HttpMethod.Delete, $"/api/quotes/{id}", _creatorToken);

        (await Send(HttpMethod.Delete, $"/api/quotes/{id}", _creatorToken))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Send(HttpMethod.Delete, $"/api/quotes/{Guid.NewGuid()}", _adminToken))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ---------- Gaps found in the Step 6 coverage review ----------

    [Fact]
    public async Task Put_DeletedQuote_Returns404()
    {
        var id = await CreateQuote(_creatorToken);
        await Send(HttpMethod.Delete, $"/api/quotes/{id}", _creatorToken);

        (await Send(HttpMethod.Put, $"/api/quotes/{id}", _creatorToken, UpdateBody()))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Send(HttpMethod.Put, $"/api/quotes/{id}", _adminToken, UpdateBody()))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Owner_WithoutWritePermission_CannotModifyOwnQuote()
    {
        // Ownership alone is not enough: the quotes.write policy is checked first.
        // (E.g. a creator whose quotes.write permission was later revoked.)
        var readerOwnedQuote = await CreateQuoteOwnedBy(await OwnerKey(Reader));

        (await Send(HttpMethod.Put, $"/api/quotes/{readerOwnedQuote}", _readerToken, UpdateBody()))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Send(HttpMethod.Delete, $"/api/quotes/{readerOwnedQuote}", _readerToken))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await GetQuote(readerOwnedQuote)).Author.Should().Be("Original author");
    }

    [Fact]
    public async Task ForgedInternalToken_WithAdminScope_Returns401()
    {
        // Correct issuer, audience and claims, but signed with a key the server doesn't know.
        var forgedKey = new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(
            RandomNumberGenerator.GetBytes(32));
        var forged = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().WriteToken(
            new System.IdentityModel.Tokens.Jwt.JwtSecurityToken(
                issuer: "Piece2",
                audience: "QuotesApi",
                claims:
                [
                    new System.Security.Claims.Claim("sub", Guid.NewGuid().ToString()),
                    new System.Security.Claims.Claim("scope", "quotes.admin quotes.write")
                ],
                expires: DateTime.UtcNow.AddMinutes(5),
                signingCredentials: new Microsoft.IdentityModel.Tokens.SigningCredentials(
                    forgedKey, Microsoft.IdentityModel.Tokens.SecurityAlgorithms.HmacSha256)));

        var legacyQuote = await CreateLegacyQuote();

        (await Send(HttpMethod.Post, "/api/quotes", forged, NewQuoteBody()))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await Send(HttpMethod.Delete, $"/api/quotes/{legacyQuote}", forged))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ExpiredInternalToken_WithWritePermission_Returns401()
    {
        // Same key, issuer, audience, subject and permission; only the lifetime differs.
        var subject = (await OwnerKey(Creator))["internal:".Length..];
        var now = DateTime.UtcNow;

        var expired = InternalToken(subject, "quotes.write",
            notBefore: now.AddMinutes(-20), expires: now.AddMinutes(-5));
        var valid = InternalToken(subject, "quotes.write",
            notBefore: now.AddMinutes(-1), expires: now.AddMinutes(5));

        (await Send(HttpMethod.Post, "/api/quotes", expired, NewQuoteBody()))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Control: the identical but unexpired token is accepted, so the 401 is due to expiry alone.
        (await Send(HttpMethod.Post, "/api/quotes", valid, NewQuoteBody()))
            .StatusCode.Should().Be(HttpStatusCode.Created);
    }

    // ---------- collections: every mutation requires quotes.write ----------

    public static TheoryData<string, string> CollectionMutations => new()
    {
        { "POST", "/api/collections" },
        { "POST", $"/api/collections/{Guid.NewGuid()}/items" },
        { "DELETE", $"/api/collections/{Guid.NewGuid()}/items/{Guid.NewGuid()}" }
    };

    [Theory]
    [MemberData(nameof(CollectionMutations))]
    public async Task CollectionMutation_Anonymous_Returns401(string method, string url)
    {
        (await Send(new HttpMethod(method), url, null, CollectionBody(method, url)))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [MemberData(nameof(CollectionMutations))]
    public async Task CollectionMutation_Reader_Returns403(string method, string url)
    {
        (await Send(new HttpMethod(method), url, _readerToken, CollectionBody(method, url)))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CollectionMutations_Writer_Succeed()
    {
        var create = await Send(HttpMethod.Post, "/api/collections", _creatorToken,
            new { name = "Favourites", ownerId = Guid.NewGuid() });
        create.StatusCode.Should().Be(HttpStatusCode.Created);
        var collectionId = (await create.Content.ReadFromJsonAsync<CollectionDto>())!.Id;

        var quoteId = await CreateQuote(_creatorToken);

        (await Send(HttpMethod.Post, $"/api/collections/{collectionId}/items", _creatorToken,
                new { quoteId }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Send(HttpMethod.Delete, $"/api/collections/{collectionId}/items/{quoteId}",
                _creatorToken))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    // ---------- helpers ----------

    private static object? CollectionBody(string method, string url) =>
        method != "POST" ? null
        : url.EndsWith("/items") ? new { quoteId = Guid.NewGuid() }
        : new { name = "Collection", ownerId = Guid.NewGuid() };

    // An Internal token signed with the app's real test key.
    private string InternalToken(string subject, string scope, DateTime notBefore, DateTime expires) =>
        new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().WriteToken(
            new System.IdentityModel.Tokens.Jwt.JwtSecurityToken(
                issuer: "Piece2",
                audience: "QuotesApi",
                claims:
                [
                    new System.Security.Claims.Claim("sub", subject),
                    new System.Security.Claims.Claim("scope", scope)
                ],
                notBefore: notBefore,
                expires: expires,
                signingCredentials: new Microsoft.IdentityModel.Tokens.SigningCredentials(
                    new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(_signingKey),
                    Microsoft.IdentityModel.Tokens.SecurityAlgorithms.HmacSha256)));

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static object NewQuoteBody() =>
        new { author = "Original author", text = "Original text" };

    private static object UpdateBody() =>
        new { author = "Changed author", text = "Changed text" };

    private async Task<HttpResponseMessage> Send(
        HttpMethod method, string url, string? token, object? body = null)
    {
        using var request = new HttpRequestMessage(method, url);

        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        if (body is not null)
            request.Content = JsonContent.Create(body);

        return await _client.SendAsync(request);
    }

    private async Task<Guid> CreateQuote(string token)
    {
        var response = await Send(HttpMethod.Post, "/api/quotes", token, NewQuoteBody());
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<QuoteDto>())!.Id;
    }

    // A quote from before creator tracking existed (CreatedBy = null).
    private Task<Guid> CreateLegacyQuote() => CreateQuoteOwnedBy(null);

    // Inserts a quote directly, bypassing the API, with the given CreatedBy.
    private async Task<Guid> CreateQuoteOwnedBy(string? createdBy)
    {
        var quote = ((QuoteCreationResult.Success)
            Quote.Create("Original author", "Original text", createdBy, _clock.UtcNow.UtcDateTime)).Value;

        await WithDb(async db =>
        {
            db.Quotes.Add(quote);
            await db.SaveChangesAsync();
        });

        return quote.Id;
    }

    private async Task<QuoteDto> GetQuote(Guid id)
    {
        var response = await Send(HttpMethod.Get, $"/api/quotes/{id}", null);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<QuoteDto>())!;
    }

    private async Task<string?> StoredCreatedBy(Guid id)
    {
        string? createdBy = null;
        await WithDb(async db =>
            createdBy = (await db.Quotes.AsNoTracking().SingleAsync(q => q.Id == id)).CreatedBy);
        return createdBy;
    }

    private async Task<DateTime?> StoredCreatedAt(Guid id)
    {
        DateTime? createdAt = null;
        await WithDb(async db =>
            createdAt = (await db.Quotes.AsNoTracking().SingleAsync(q => q.Id == id)).CreatedAt);
        return createdAt;
    }

    private async Task<int> QuoteCount()
    {
        var count = 0;
        await WithDb(async db => count = await db.Quotes.CountAsync());
        return count;
    }

    private async Task<string> OwnerKey(string email)
    {
        Guid userId = Guid.Empty;
        await WithDb(async db =>
            userId = (await db.Users.AsNoTracking().SingleAsync(u => u.Email == email)).Id);
        return $"internal:{userId}";
    }

    private async Task<string> Login(string email)
    {
        var response = await _client.PostAsJsonAsync(
            "/api/auth/login", new { email, password = Password });
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<TokenResponse>())!.AccessToken;
    }

    private async Task WithDb(Func<QuotesDbContext, Task> action)
    {
        using var scope = _factory.Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<QuotesDbContext>());
    }

    private sealed record QuoteDto(Guid Id, string Author, string Text);

    private sealed class SettableClock(DateTimeOffset start) : IClock
    {
        public DateTimeOffset UtcNow { get; private set; } = start;

        public void Set(DateTimeOffset utcNow) => UtcNow = utcNow;
    }

    private sealed record QuotePage(List<QuoteDto> Items);

    private sealed record CollectionDto(Guid Id);

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string AccessToken);
}
