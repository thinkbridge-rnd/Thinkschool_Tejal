using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Piece2.Data;

namespace Tests.Integration;

// The caller matrix for GET /api/quotes/protected and the write endpoints: internal users,
// Entra users (delegated tokens) and Managed Identities (app-only tokens). Every request goes
// through the real HTTP pipeline; Entra tokens are signed by a test key, so no tenant is needed.
public sealed class ProtectedQuotesEndpointTests : IAsyncLifetime
{
    private const string Protected = "/api/quotes/protected";
    private const string Password = "Test@12345";
    private const string TenantId = "11111111-2222-3333-4444-555555555555";
    private const string IssuerV2 = $"https://login.microsoftonline.com/{TenantId}/v2.0";
    private const string IssuerV1 = $"https://sts.windows.net/{TenantId}/";
    private const string ClientId = "test-client-id";
    private const string AppIdUri = "api://test-client-id";
    private const string UserOid = "aaaaaaaa-0000-0000-0000-000000000001";
    private const string AppOid = "bbbbbbbb-0000-0000-0000-000000000002";

    private readonly RsaSecurityKey _entraKey = new(RSA.Create(2048)) { KeyId = "test-entra-key" };

    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"piece2-protected-{Guid.NewGuid():N}.db");

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Testing");
            b.UseSetting("Jwt:SecretKey", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
            b.UseSetting("ConnectionStrings:Quotes", $"Data Source={_dbPath}");
            b.UseSetting("AzureAd:TenantId", TenantId);
            b.UseSetting("AzureAd:ClientId", ClientId);
            b.UseSetting("AzureAd:Audience", AppIdUri);
            b.ConfigureTestServices(services =>
                services.PostConfigure<JwtBearerOptions>("Entra", options =>
                {
                    var metadata = new OpenIdConnectConfiguration();
                    metadata.SigningKeys.Add(_entraKey);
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

    // ---------- the matrix: one row per caller ----------

    // own: update and delete of a quote the caller created (for callers who cannot create,
    // of somebody else's quote, which must fail the same way).
    [Theory]
    [InlineData("anonymous", 401, 401, 401, 401)]
    [InlineData("internal:reader@piece2.local", 200, 403, 403, 403)]
    [InlineData("internal:test@piece7.local", 200, 403, 403, 403)]
    [InlineData("internal:creator@piece2.local", 200, 201, 200, 403)]
    [InlineData("internal:admin@piece2.local", 200, 201, 200, 200)]
    [InlineData("entra-user:", 200, 403, 403, 403)]
    [InlineData("entra-user:quotes.write", 200, 201, 200, 403)]
    [InlineData("entra-user:quotes.write quotes.admin", 200, 201, 200, 200)]
    [InlineData("entra-app:quotes.read", 200, 403, 403, 403)]
    [InlineData("entra-app:", 403, 403, 403, 403)]
    [InlineData("entra-app:quotes.write quotes.admin", 403, 403, 403, 403)] // wrongly assigned roles
    [InlineData("entra-app:quotes.read quotes.write quotes.admin", 200, 403, 403, 403)]
    public async Task Caller_GetsExactlyTheExpectedAccess(
        string caller, int read, int create, int own, int others)
    {
        var token = await TokenFor(caller);
        var othersQuote = await CreateQuoteByAnotherUser();

        (await Status(HttpMethod.Get, Protected, token)).Should().Be(read);

        var created = await Send(HttpMethod.Post, "/api/quotes", token, Body());
        ((int)created.StatusCode).Should().Be(create);

        var ownQuote = create == 201
            ? (await created.Content.ReadFromJsonAsync<QuoteDto>())!.Id
            : othersQuote;

        (await Status(HttpMethod.Put, $"/api/quotes/{ownQuote}", token, Body())).Should().Be(own);
        (await Status(HttpMethod.Put, $"/api/quotes/{othersQuote}", token, Body())).Should().Be(others);

        // A successful delete is 204 instead of 200.
        (await Status(HttpMethod.Delete, $"/api/quotes/{othersQuote}", token))
            .Should().Be(others == 200 ? 204 : others);

        if (create == 201)
            (await Status(HttpMethod.Delete, $"/api/quotes/{ownQuote}", token)).Should().Be(204);
    }

    // ---------- tokens that must not authenticate at all ----------

    [Theory]
    [InlineData("malformed")]
    [InlineData("expired")]
    [InlineData("wrong-issuer")]
    [InlineData("wrong-audience")]
    [InlineData("wrong-key")]
    [InlineData("no-scp-no-idtyp")]   // e.g. an ID token, even one that carries quotes.read
    [InlineData("idtyp-user")]
    [InlineData("other-scope")]
    [InlineData("other-scope-and-idtyp-app")]
    public async Task InvalidEntraToken_Returns401(string defect)
    {
        var now = DateTime.UtcNow;
        string[] read = ["quotes.read"];
        var token = defect switch
        {
            "malformed" => "not.a.token",
            "expired" => Token(read, idtyp: "app", notBefore: now.AddMinutes(-30), expires: now.AddMinutes(-10)),
            "wrong-issuer" => Token(read, idtyp: "app",
                issuer: "https://sts.windows.net/99999999-2222-3333-4444-555555555555/"),
            "wrong-audience" => Token(read, idtyp: "app", audience: "api://some-other-api"),
            "wrong-key" => Token(read, idtyp: "app",
                key: new RsaSecurityKey(RSA.Create(2048)) { KeyId = "test-entra-key" }),
            "no-scp-no-idtyp" => Token(read),
            "idtyp-user" => Token(read, idtyp: "user"),
            "other-scope" => Token(read, scope: "something_else"),
            "other-scope-and-idtyp-app" => Token(read, scope: "something_else", idtyp: "app"),
            _ => throw new ArgumentOutOfRangeException(nameof(defect))
        };

        (await Status(HttpMethod.Get, Protected, token)).Should().Be(401);
    }

    // CanReadToken only checks the x.y.z shape, so these reach the scheme selector's decoder.
    [Theory]
    [InlineData("not.a.token")]
    [InlineData("e30.YWJj.c2ln")]  // payload is not JSON
    [InlineData("e30.W10.c2ln")]   // payload is a JSON array
    [InlineData("e30.e30.c2ln")]   // empty header and payload
    [InlineData("e30.eyJpc3MiOjF9.c2ln")] // iss is a number
    [InlineData("eyJjdHkiOlsxXX0.eyJpc3MiOiJhIn0.c2ln")]     // header {"cty":[1]}
    [InlineData("eyJjdHkiOltudWxsXX0.eyJpc3MiOiJhIn0.c2ln")] // header {"cty":[null]}
    [InlineData("a.b.c.d.e")]
    [InlineData("plain-text")]
    public async Task UndecodableToken_IsRejected_AndNeverBreaksPublicReads(string token)
    {
        (await Status(HttpMethod.Get, Protected, token)).Should().Be(401);
        (await Status(HttpMethod.Post, "/api/quotes", token, Body())).Should().Be(401);
        (await Status(HttpMethod.Get, "/api/quotes", token)).Should().Be(200);
    }

    // Managed Identity tokens are v1.0 by default: sts.windows.net issuer, Application ID URI audience.
    [Theory]
    [InlineData(IssuerV1, AppIdUri)]
    [InlineData(IssuerV2, ClientId)]
    public async Task ManagedIdentity_BothTokenVersions_AreAccepted(string issuer, string audience)
    {
        var token = Token(["quotes.read"], idtyp: "app", issuer: issuer, audience: audience);

        (await Status(HttpMethod.Get, Protected, token)).Should().Be(200);
    }

    [Fact]
    public async Task ManagedIdentity_CannotUseCollections()
    {
        var token = await TokenFor("entra-app:quotes.read quotes.write");

        (await Status(HttpMethod.Post, "/api/collections", token, new { name = "By an app" }))
            .Should().Be(403);
        (await Status(HttpMethod.Get, $"/api/collections/{Guid.NewGuid()}", token)).Should().Be(404);
    }

    // ---------- contract ----------

    [Fact]
    public async Task Protected_ReturnsTheSameBodyAsThePublicList_WhichStaysPublic()
    {
        await CreateQuoteByAnotherUser();
        await CreateQuoteByAnotherUser();
        var token = await TokenFor("entra-app:quotes.read");

        var publicList = await Send(HttpMethod.Get, "/api/quotes?page=1&size=1", null);
        var protectedList = await Send(HttpMethod.Get, $"{Protected}?page=1&size=1", token);

        publicList.StatusCode.Should().Be(HttpStatusCode.OK);
        protectedList.StatusCode.Should().Be(HttpStatusCode.OK);

        var body = await publicList.Content.ReadAsStringAsync();
        (await protectedList.Content.ReadAsStringAsync()).Should().Be(body);

        using var json = JsonDocument.Parse(body);
        json.RootElement.EnumerateObject().Select(p => p.Name)
            .Should().Equal("page", "size", "totalCount", "totalPages", "items");
        json.RootElement.GetProperty("totalCount").GetInt32().Should().Be(2);
    }

    [Fact]
    public async Task Protected_InvalidPaging_Returns400()
    {
        var token = await TokenFor("entra-app:quotes.read");

        (await Status(HttpMethod.Get, $"{Protected}?page=0", token)).Should().Be(400);
    }

    // ---------- helpers ----------

    // "anonymous", "internal:{email}", "entra-user:{roles}" or "entra-app:{roles}"
    private async Task<string?> TokenFor(string caller)
    {
        var parts = caller.Split(':', 2);
        string[] Roles() => parts[1].Split(' ', StringSplitOptions.RemoveEmptyEntries);

        return parts[0] switch
        {
            "anonymous" => null,
            "internal" => await Login(parts[1]),
            "entra-user" => Token(Roles(), scope: "access_as_user", oid: UserOid),
            "entra-app" => Token(Roles(), idtyp: "app"),
            _ => throw new ArgumentOutOfRangeException(nameof(caller))
        };
    }

    private async Task<string> Login(string email)
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login", new { email, password = Password });
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<LoginDto>())!.AccessToken;
    }

    private string Token(
        string[] roles,
        string? scope = null,
        string? idtyp = null,
        string oid = AppOid,
        string issuer = IssuerV1,
        string audience = AppIdUri,
        DateTime? notBefore = null,
        DateTime? expires = null,
        SecurityKey? key = null)
    {
        var claims = new List<Claim> { new("oid", oid), new("tid", TenantId) };
        if (scope is not null) claims.Add(new Claim("scp", scope));
        if (idtyp is not null) claims.Add(new Claim("idtyp", idtyp));
        claims.AddRange(roles.Select(role => new Claim("roles", role)));

        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer, audience, claims,
            notBefore ?? DateTime.UtcNow.AddMinutes(-1),
            expires ?? DateTime.UtcNow.AddMinutes(10),
            new SigningCredentials(key ?? _entraKey, SecurityAlgorithms.RsaSha256)));
    }

    // An Entra writer that no matrix row uses.
    private async Task<Guid> CreateQuoteByAnotherUser()
    {
        var token = Token(["quotes.write"], scope: "access_as_user", oid: "cccccccc-0000-0000-0000-000000000003");
        var response = await Send(HttpMethod.Post, "/api/quotes", token, Body());
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<QuoteDto>())!.Id;
    }

    private static object Body() => new { author = "Author", text = "Text" };

    private async Task<int> Status(HttpMethod method, string url, string? token, object? body = null) =>
        (int)(await Send(method, url, token, body)).StatusCode;

    private async Task<HttpResponseMessage> Send(HttpMethod method, string url, string? token, object? body = null)
    {
        using var request = new HttpRequestMessage(method, url);
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) request.Content = JsonContent.Create(body);
        return await _client.SendAsync(request);
    }

    private sealed record QuoteDto(Guid Id);

    private sealed record LoginDto([property: JsonPropertyName("access_token")] string AccessToken);
}
