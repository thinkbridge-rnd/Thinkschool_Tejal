using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Tests.Integration;

// Exercises the "Entra" JwtBearer scheme with an in-memory signing key and a static
// copy of the tenant's v2.0 OpenID Connect metadata (no network calls).
public sealed class EntraIssuerTests : IAsyncLifetime
{
    private const string TenantId = "11111111-2222-3333-4444-555555555555";
    private const string OtherTenantId = "99999999-8888-7777-6666-555555555555";
    private const string ClientId = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee";
    private const string AppIdUri = "api://aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee";

    private const string V2Issuer = $"https://login.microsoftonline.com/{TenantId}/v2.0";
    private const string V1Issuer = $"https://sts.windows.net/{TenantId}/";

    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"piece1-entra-{Guid.NewGuid():N}.db");

    private readonly RsaSecurityKey _signingKey =
        new(RSA.Create(2048)) { KeyId = "test-key" };

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public Task InitializeAsync()
    {
        // Mirrors what https://login.microsoftonline.com/{tenant}/v2.0/.well-known/openid-configuration returns.
        var metadata = new OpenIdConnectConfiguration { Issuer = V2Issuer };
        metadata.SigningKeys.Add(_signingKey);

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Testing");
            b.UseSetting("Jwt:SecretKey", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
            b.UseSetting("ConnectionStrings:Quotes", $"Data Source={_dbPath}");
            b.UseSetting("AzureAd:TenantId", TenantId);
            b.UseSetting("AzureAd:ClientId", ClientId);
            b.UseSetting("AzureAd:Audience", AppIdUri);

            b.ConfigureTestServices(services =>
                services.PostConfigure<JwtBearerOptions>("Entra", o =>
                {
                    o.Configuration = metadata;
                    o.ConfigurationManager =
                        new StaticConfigurationManager<OpenIdConnectConfiguration>(metadata);
                }));
        });

        _client = _factory.CreateClient();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
    }

    [Fact]
    public async Task V2_token_from_configured_tenant_is_accepted() =>
        (await CallProtected(CreateToken(V2Issuer, ClientId, "2.0")))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

    [Fact]
    public async Task V1_token_from_configured_tenant_is_accepted() =>
        (await CallProtected(CreateToken(V1Issuer, AppIdUri, "1.0")))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

    [Theory]
    [InlineData($"https://sts.windows.net/{OtherTenantId}/", "1.0")]
    [InlineData($"https://login.microsoftonline.com/{OtherTenantId}/v2.0", "2.0")]
    public async Task Token_from_another_tenant_is_rejected(string issuer, string version) =>
        (await CallProtected(CreateToken(issuer, AppIdUri, version)))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

    [Fact]
    public async Task Token_without_required_scope_is_rejected() =>
        (await CallProtected(CreateToken(V1Issuer, AppIdUri, "1.0", scope: "other")))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

    // DELETE of an unknown id: 404 once authenticated, 401 otherwise.
    private async Task<HttpResponseMessage> CallProtected(string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/quotes/{Guid.NewGuid()}");
        request.Headers.Authorization = new("Bearer", token);
        return await _client.SendAsync(request);
    }

    private string CreateToken(string issuer, string audience, string version, string scope = "access_as_user") =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            Expires = DateTime.UtcNow.AddMinutes(5),
            Subject = new ClaimsIdentity(new[]
            {
                new Claim("ver", version),
                new Claim("scp", scope),
                new Claim("tid", TenantId),
            }),
            SigningCredentials = new SigningCredentials(_signingKey, SecurityAlgorithms.RsaSha256),
        });
}
