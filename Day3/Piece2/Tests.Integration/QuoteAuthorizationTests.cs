using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Piece2.Authorization;
using Piece2.Data;
using Piece2.Models;

namespace Tests.Integration;

// Exercises the real policies and handlers registered in Program.cs.
// Internal callers use real tokens from /api/auth/login, validated by the Smart/Internal schemes.
// Entra callers use hand-built claims with the Entra issuer (real Entra tokens need Azure).
public sealed class QuoteAuthorizationTests : IAsyncLifetime
{
    private const string Password = "Test@12345";
    private const string TenantId = "11111111-2222-3333-4444-555555555555";
    private const string EntraIssuer = $"https://login.microsoftonline.com/{TenantId}/v2.0";
    private const string EntraIssuerV1 = $"https://sts.windows.net/{TenantId}/";
    private const string EntraOid = "aaaaaaaa-0000-0000-0000-000000000001";

    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"piece2-authz-{Guid.NewGuid():N}.db");

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;
    private IAuthorizationService _authorization = null!;

    public async Task InitializeAsync()
    {
        var secretKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Testing");
            b.UseSetting("Jwt:SecretKey", secretKey);
            b.UseSetting("ConnectionStrings:Quotes", $"Data Source={_dbPath}");
            // Placeholder Entra config so Program.cs computes the Entra issuers.
            b.UseSetting("AzureAd:TenantId", TenantId);
            b.UseSetting("AzureAd:ClientId", "test-client-id");
        });

        _client = _factory.CreateClient();
        _authorization = _factory.Services.GetRequiredService<IAuthorizationService>();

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

    // ---------- Internal JWT: real tokens ----------

    [Theory]
    [InlineData("reader@piece2.local", false, false)]
    [InlineData("creator@piece2.local", true, false)]
    [InlineData("admin@piece2.local", true, true)]
    public async Task Internal_PermissionPolicies_FollowDatabasePermissions(
        string email, bool canWrite, bool isAdmin)
    {
        var user = await InternalUser(email);

        (await Allowed(user, Policies.QuotesWrite)).Should().Be(canWrite);
        (await Allowed(user, Policies.QuotesAdmin)).Should().Be(isAdmin);
    }

    [Fact]
    public async Task Internal_Creator_CanModifyOnlyOwnQuote()
    {
        var creator = await InternalUser("creator@piece2.local");
        var own = QuoteBy(await InternalKey("creator@piece2.local"));
        var others = QuoteBy(await InternalKey("admin@piece2.local"));

        (await CanModify(creator, own)).Should().BeTrue();
        (await CanModify(creator, others)).Should().BeFalse();
        (await CanModify(creator, QuoteBy(null))).Should().BeFalse();
    }

    [Fact]
    public async Task Internal_Reader_CannotModifyOthersQuote()
    {
        var reader = await InternalUser("reader@piece2.local");

        (await CanModify(reader, QuoteBy(await InternalKey("creator@piece2.local"))))
            .Should().BeFalse();
        (await CanModify(reader, QuoteBy(null))).Should().BeFalse();
    }

    [Fact]
    public async Task Internal_Admin_CanModifyAnyQuoteIncludingLegacy()
    {
        var admin = await InternalUser("admin@piece2.local");

        (await CanModify(admin, QuoteBy(await InternalKey("creator@piece2.local"))))
            .Should().BeTrue();
        (await CanModify(admin, QuoteBy("entra:someone-else"))).Should().BeTrue();
        (await CanModify(admin, QuoteBy(null))).Should().BeTrue();
    }

    [Fact]
    public async Task Internal_OwnerKey_IsInternalPrefixPlusUserId()
    {
        var creator = await InternalUser("creator@piece2.local");
        var identity = _factory.Services.GetRequiredService<CallerIdentity>();

        identity.GetOwnerKey(creator)
            .Should().Be(await InternalKey("creator@piece2.local"));
    }

    // ---------- Entra JWT: hand-built claims ----------

    [Fact]
    public async Task Entra_WriteRole_GrantsWriteAndOwnQuoteOnly()
    {
        var user = EntraUser(roles: [Permissions.QuotesWrite]);

        (await Allowed(user, Policies.QuotesWrite)).Should().BeTrue();
        (await Allowed(user, Policies.QuotesAdmin)).Should().BeFalse();
        (await CanModify(user, QuoteBy($"entra:{EntraOid}"))).Should().BeTrue();
        (await CanModify(user, QuoteBy("entra:another-oid"))).Should().BeFalse();
        (await CanModify(user, QuoteBy(null))).Should().BeFalse();
    }

    [Fact]
    public async Task Entra_AdminRole_CanModifyAnyQuote()
    {
        var user = EntraUser(roles: [Permissions.QuotesWrite, Permissions.QuotesAdmin]);

        (await Allowed(user, Policies.QuotesAdmin)).Should().BeTrue();
        (await CanModify(user, QuoteBy("internal:someone"))).Should().BeTrue();
        (await CanModify(user, QuoteBy(null))).Should().BeTrue();
    }

    [Fact]
    public async Task Entra_V1Issuer_IsAlsoTrusted()
    {
        var user = EntraUser(roles: [Permissions.QuotesWrite], issuer: EntraIssuerV1);

        (await Allowed(user, Policies.QuotesWrite)).Should().BeTrue();
    }

    [Fact]
    public async Task Entra_AccessAsUserScope_IsNotAQuotePermission()
    {
        var user = EntraUser(roles: []); // has scp=access_as_user, no App Roles

        (await Allowed(user, Policies.QuotesWrite)).Should().BeFalse();
        (await Allowed(user, Policies.QuotesAdmin)).Should().BeFalse();
        (await CanModify(user, QuoteBy("internal:x"))).Should().BeFalse();
    }

    // ---------- Claims from the wrong issuer are ignored ----------

    [Fact]
    public async Task RolesClaim_FromInternalIssuer_IsIgnored()
    {
        var user = Principal("Piece2",
            new("sub", "x"), new("roles", Permissions.QuotesAdmin));

        (await Allowed(user, Policies.QuotesAdmin)).Should().BeFalse();
    }

    [Fact]
    public async Task ScopeClaim_FromEntraIssuer_IsIgnored()
    {
        var user = Principal(EntraIssuer,
            new("oid", EntraOid), new("scope", "quotes.write quotes.admin"));

        (await Allowed(user, Policies.QuotesWrite)).Should().BeFalse();
        (await Allowed(user, Policies.QuotesAdmin)).Should().BeFalse();
    }

    [Fact]
    public async Task Claims_FromUnknownIssuer_AreIgnored()
    {
        var user = Principal("https://evil.example",
            new("sub", "x"), new("oid", EntraOid),
            new("scope", Permissions.QuotesAdmin), new("roles", Permissions.QuotesAdmin));

        (await Allowed(user, Policies.QuotesAdmin)).Should().BeFalse();
        (await CanModify(user, QuoteBy("internal:x"))).Should().BeFalse();
        (await CanModify(user, QuoteBy($"entra:{EntraOid}"))).Should().BeFalse();
    }

    [Fact]
    public async Task EntraUser_DoesNotOwnInternalQuoteWithSameId()
    {
        // Same raw id, different prefix: identities never collide across issuers.
        var user = EntraUser(roles: [Permissions.QuotesWrite]);

        (await CanModify(user, QuoteBy($"internal:{EntraOid}"))).Should().BeFalse();
    }

    [Fact]
    public async Task Anonymous_IsDenied()
    {
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());

        (await Allowed(anonymous, Policies.QuotesWrite)).Should().BeFalse();
        (await CanModify(anonymous, QuoteBy(null))).Should().BeFalse();
    }

    // ---------- helpers ----------

    private async Task<bool> Allowed(ClaimsPrincipal user, string policy) =>
        (await _authorization.AuthorizeAsync(user, policy)).Succeeded;

    // Resource-based check, exactly as the endpoints will call it.
    private async Task<bool> CanModify(ClaimsPrincipal user, Quote quote) =>
        (await _authorization.AuthorizeAsync(user, quote, Policies.QuoteOwnerOrAdmin)).Succeeded;

    private static Quote QuoteBy(string? createdBy) =>
        ((QuoteCreationResult.Success)Quote.Create("Author", "Text", createdBy)).Value;

    private static ClaimsPrincipal EntraUser(string[] roles, string issuer = EntraIssuer)
    {
        var claims = new List<Claim> { new("oid", EntraOid), new("scp", "access_as_user") };
        claims.AddRange(roles.Select(role => new Claim("roles", role)));
        return Principal(issuer, [.. claims]);
    }

    // Re-creates each claim with the given issuer, the way a validated token would.
    private static ClaimsPrincipal Principal(string issuer, params Claim[] claims) =>
        new(new ClaimsIdentity(
            claims.Select(c => new Claim(c.Type, c.Value, ClaimValueTypes.String, issuer)),
            authenticationType: "Test"));

    private async Task<string> InternalKey(string email)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Email == email);
        return $"internal:{user.Id}";
    }

    // Logs in for real, then authenticates the access token through the app's Smart scheme.
    private async Task<ClaimsPrincipal> InternalUser(string email)
    {
        var response = await _client.PostAsJsonAsync(
            "/api/auth/login", new { email, password = Password });
        response.EnsureSuccessStatusCode();
        var token = (await response.Content.ReadFromJsonAsync<TokenResponse>())!.AccessToken;

        using var scope = _factory.Services.CreateScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        http.Request.Headers.Authorization = $"Bearer {token}";

        var result = await http.AuthenticateAsync("Smart");
        result.Succeeded.Should().BeTrue();
        return result.Principal!;
    }

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string AccessToken);
}
