using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Piece2.Data;
using Piece2.Models;

namespace Tests.Integration;

// Collection ownership through the real HTTP pipeline, for both token types:
//   Internal: real tokens from /api/auth/login (owner key "internal:{user id}")
//   Entra:    Entra-shaped tokens signed by a test RSA key that replaces the tenant's
//             published keys (owner key "entra:{oid}"); no Azure tenant or network needed.
// The owner is always taken from the token. A collection someone else owns answers 404,
// the same as a missing one, and quotes.write never grants access to it.
public sealed class CollectionOwnershipTests : IAsyncLifetime
{
    private const string Password = "Test@12345";
    private const string Reader = "reader@piece2.local";   // no permissions
    private const string Creator = "creator@piece2.local"; // quotes.write
    private const string Admin = "admin@piece2.local";     // quotes.write + quotes.admin
    private const string TenantId = "11111111-2222-3333-4444-555555555555";
    private const string EntraIssuer = $"https://login.microsoftonline.com/{TenantId}/v2.0";
    private const string EntraClientId = "test-client-id";
    private const string EntraOid = "aaaaaaaa-0000-0000-0000-000000000001";
    private const string OtherEntraOid = "aaaaaaaa-0000-0000-0000-000000000002";

    private readonly RsaSecurityKey _entraSigningKey =
        new(RSA.Create(2048)) { KeyId = "test-entra-key" };

    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"piece2-collections-{Guid.NewGuid():N}.db");

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        var secretKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Testing");
            b.UseSetting("Jwt:SecretKey", secretKey);
            b.UseSetting("ConnectionStrings:Quotes", $"Data Source={_dbPath}");
            b.UseSetting("AzureAd:TenantId", TenantId);
            b.UseSetting("AzureAd:ClientId", EntraClientId);

            b.ConfigureTestServices(services =>
                services.PostConfigure<JwtBearerOptions>("Entra", options =>
                {
                    var metadata = new OpenIdConnectConfiguration();
                    metadata.SigningKeys.Add(_entraSigningKey);
                    options.Configuration = metadata;
                    options.ConfigurationManager =
                        new StaticConfigurationManager<OpenIdConnectConfiguration>(metadata);
                }));
        });

        _client = _factory.CreateClient();

        using var scope = _factory.Services.CreateScope();
        await DevelopmentUserSeeder.SeedAsync(
            scope.ServiceProvider.GetRequiredService<QuotesDbContext>());
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
    }

    // ---------- Create: owner comes from the token ----------

    [Fact]
    public async Task Create_InternalUser_WithoutOwnerId_IsOwnedByInternalKey()
    {
        var token = await Login(Creator);

        var response = await Send(HttpMethod.Post, "/api/collections", token, new { name = "Favourites" });

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = (await response.Content.ReadFromJsonAsync<CollectionBody>())!;
        var expectedOwner = await InternalKey(Creator);
        created.OwnerId.Should().Be(expectedOwner);
        (await StoredOwner(created.Id)).Should().Be(expectedOwner);
    }

    [Fact]
    public async Task Create_EntraUser_WithoutOwnerId_IsOwnedByEntraKey()
    {
        var token = EntraToken(EntraOid, roles: [Permissions.QuotesWrite]);

        var response = await Send(HttpMethod.Post, "/api/collections", token, new { name = "Favourites" });

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = (await response.Content.ReadFromJsonAsync<CollectionBody>())!;
        created.OwnerId.Should().Be($"entra:{EntraOid}");
        (await StoredOwner(created.Id)).Should().Be($"entra:{EntraOid}");

        // The Entra owner can read it back.
        (await Send(HttpMethod.Get, $"/api/collections/{created.Id}", token))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Create_OwnerIdInBody_IsIgnored()
    {
        var token = await Login(Creator);

        // An old client, or an attacker, still sending ownerId cannot pick the owner.
        var response = await Send(HttpMethod.Post, "/api/collections", token,
            new { name = "Favourites", ownerId = $"entra:{EntraOid}" });

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = (await response.Content.ReadFromJsonAsync<CollectionBody>())!;
        created.OwnerId.Should().Be(await InternalKey(Creator));
    }

    [Fact]
    public async Task Create_WriteTokenWithoutTrustedIdentity_Returns403()
    {
        // Entra-signed with the write role, but no "oid": there is no owner to record.
        var token = EntraToken(oid: null, roles: [Permissions.QuotesWrite]);

        (await Send(HttpMethod.Post, "/api/collections", token, new { name = "Favourites" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // ---------- Cross-user access ----------

    [Fact]
    public async Task InternalUser_CannotReadAddOrRemove_OnAnotherInternalUsersCollection()
    {
        var (collectionId, quoteId) = await CollectionWithOneItem(await Login(Creator));
        var other = await Login(Admin); // quotes.write + quotes.admin, still not the owner

        await AssertNoAccess(other, collectionId, quoteId);
        await AssertUnchanged(await Login(Creator), collectionId, quoteId);
    }

    [Fact]
    public async Task EntraUser_CannotReadAddOrRemove_OnAnotherEntraUsersCollection()
    {
        var owner = EntraToken(EntraOid, roles: [Permissions.QuotesWrite]);
        var (collectionId, quoteId) = await CollectionWithOneItem(owner);
        var other = EntraToken(OtherEntraOid, roles: [Permissions.QuotesWrite]);

        await AssertNoAccess(other, collectionId, quoteId);
        await AssertUnchanged(owner, collectionId, quoteId);
    }

    [Fact]
    public async Task InternalAndEntraUsers_CannotAccessEachOthersCollections()
    {
        var internalOwner = await Login(Creator);
        var entraOwner = EntraToken(EntraOid, roles: [Permissions.QuotesWrite]);
        var (internalCollection, internalItem) = await CollectionWithOneItem(internalOwner);
        var (entraCollection, entraItem) = await CollectionWithOneItem(entraOwner);

        await AssertNoAccess(entraOwner, internalCollection, internalItem);
        await AssertNoAccess(internalOwner, entraCollection, entraItem);
        await AssertUnchanged(internalOwner, internalCollection, internalItem);
        await AssertUnchanged(entraOwner, entraCollection, entraItem);
    }

    [Fact]
    public async Task ReaderWithoutWritePermission_CannotReadAnotherUsersCollection()
    {
        var (collectionId, _) = await CollectionWithOneItem(await Login(Creator));

        (await Send(HttpMethod.Get, $"/api/collections/{collectionId}", await Login(Reader)))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ---------- quotes.write is still required for writes ----------

    [Fact]
    public async Task InternalReader_WithoutQuotesWrite_GetsForbiddenOnEveryWrite()
    {
        var reader = await Login(Reader);
        var id = Guid.NewGuid();

        (await Send(HttpMethod.Post, "/api/collections", reader, new { name = "Favourites" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Send(HttpMethod.Post, $"/api/collections/{id}/items", reader, new { quoteId = Guid.NewGuid() }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Send(HttpMethod.Delete, $"/api/collections/{id}/items/{Guid.NewGuid()}", reader))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task EntraUser_WithoutWriteRole_GetsForbiddenOnEveryWrite_EvenOnOwnCollection()
    {
        // The owner created it while holding the write role...
        var (collectionId, quoteId) = await CollectionWithOneItem(
            EntraToken(EntraOid, roles: [Permissions.QuotesWrite]));
        // ...and later calls without it: ownership alone does not allow writes.
        var withoutRole = EntraToken(EntraOid, roles: []);

        (await Send(HttpMethod.Post, "/api/collections", withoutRole, new { name = "Favourites" }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Send(HttpMethod.Post, $"/api/collections/{collectionId}/items", withoutRole,
                new { quoteId = Guid.NewGuid() }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await Send(HttpMethod.Delete, $"/api/collections/{collectionId}/items/{quoteId}", withoutRole))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Reading needs only ownership.
        (await Send(HttpMethod.Get, $"/api/collections/{collectionId}", withoutRole))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Anonymous_GetsUnauthorizedOnEveryEndpoint()
    {
        var id = Guid.NewGuid();

        (await Send(HttpMethod.Post, "/api/collections", null, new { name = "Favourites" }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await Send(HttpMethod.Get, $"/api/collections/{id}", null))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await Send(HttpMethod.Post, $"/api/collections/{id}/items", null, new { quoteId = Guid.NewGuid() }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await Send(HttpMethod.Delete, $"/api/collections/{id}/items/{Guid.NewGuid()}", null))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ---------- Owner keeps full functionality ----------

    [Fact]
    public async Task Owner_CanCreateReadAddAndRemove()
    {
        var token = await Login(Creator);
        var (collectionId, quoteId) = await CollectionWithOneItem(token);

        (await Send(HttpMethod.Delete, $"/api/collections/{collectionId}/items/{quoteId}", token))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var read = (await (await Send(HttpMethod.Get, $"/api/collections/{collectionId}", token))
            .Content.ReadFromJsonAsync<CollectionBody>())!;
        read.Items.Should().BeEmpty();
    }

    // ---------- Helpers ----------

    // Read, add and remove by a non-owner all answer 404, like a collection that does not exist.
    private async Task AssertNoAccess(string token, Guid collectionId, Guid existingQuoteId)
    {
        var newQuoteId = await CreateQuote(token);

        (await Send(HttpMethod.Get, $"/api/collections/{collectionId}", token))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Send(HttpMethod.Post, $"/api/collections/{collectionId}/items", token, new { quoteId = newQuoteId }))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Send(HttpMethod.Delete, $"/api/collections/{collectionId}/items/{existingQuoteId}", token))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // The owner still sees exactly the one original item.
    private async Task AssertUnchanged(string ownerToken, Guid collectionId, Guid quoteId)
    {
        var response = await Send(HttpMethod.Get, $"/api/collections/{collectionId}", ownerToken);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = (await response.Content.ReadFromJsonAsync<CollectionBody>())!;
        body.Items.Select(item => item.QuoteId).Should().Equal(quoteId);
    }

    private async Task<(Guid CollectionId, Guid QuoteId)> CollectionWithOneItem(string token)
    {
        var quoteId = await CreateQuote(token);

        var created = await Send(HttpMethod.Post, "/api/collections", token, new { name = "Favourites" });
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var collectionId = (await created.Content.ReadFromJsonAsync<CollectionBody>())!.Id;

        (await Send(HttpMethod.Post, $"/api/collections/{collectionId}/items", token, new { quoteId }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        return (collectionId, quoteId);
    }

    private async Task<Guid> CreateQuote(string token)
    {
        var response = await Send(HttpMethod.Post, "/api/quotes", token,
            new { author = "Ada Lovelace", text = $"Quote {Guid.NewGuid():N}" });
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<IdBody>())!.Id;
    }

    private async Task<string> Login(string email)
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login", new { email, password = Password });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TokenResponse>())!.AccessToken;
    }

    private async Task<string> InternalKey(string email)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Email == email);
        return $"internal:{user.Id}";
    }

    private async Task<string> StoredOwner(Guid collectionId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        return (await db.Collections.AsNoTracking().SingleAsync(c => c.Id == collectionId)).OwnerId;
    }

    private async Task<HttpResponseMessage> Send(HttpMethod method, string url, string? token, object? body = null)
    {
        using var request = new HttpRequestMessage(method, url);
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
            request.Content = JsonContent.Create(body);
        return await _client.SendAsync(request);
    }

    // An Entra-shaped delegated access token (oid, scp, roles), signed with the test key.
    private string EntraToken(string? oid, string[] roles)
    {
        var claims = new List<Claim> { new("tid", TenantId), new("scp", "access_as_user") };
        if (oid is not null)
            claims.Add(new Claim("oid", oid));
        claims.AddRange(roles.Select(role => new Claim("roles", role)));

        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: EntraIssuer,
            audience: EntraClientId,
            claims: claims,
            notBefore: DateTime.UtcNow.AddMinutes(-1),
            expires: DateTime.UtcNow.AddMinutes(10),
            signingCredentials: new SigningCredentials(_entraSigningKey, SecurityAlgorithms.RsaSha256)));
    }

    private sealed record IdBody(Guid Id);

    private sealed record CollectionItemBody(Guid QuoteId, DateTimeOffset AddedAt);

    private sealed record CollectionBody(Guid Id, string Name, string OwnerId, List<CollectionItemBody> Items);

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string AccessToken);
}
