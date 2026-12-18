
using Microsoft.EntityFrameworkCore;
using Piece1.Data;
using Piece1.Models;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Piece1.Endpoints;
using Piece1.Extensions;
using Piece1.Middleware;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddInfrastructure(builder.Configuration);

builder.Services.AddTransient<ExceptionHandlingMiddleware>();

// Validate JWT secret key.
var secretKey = builder.Configuration["Jwt:SecretKey"];

if (string.IsNullOrWhiteSpace(secretKey))
{
    Console.ForegroundColor = ConsoleColor.Red;
    Console.WriteLine("\n========================================");
    Console.WriteLine(" ERROR: JWT SECRET KEY IS MISSING!");
    Console.WriteLine("========================================");

    Console.ForegroundColor = ConsoleColor.Yellow;
    Console.WriteLine("\nTo fix this, open PowerShell and run:");

    Console.ForegroundColor = ConsoleColor.Green;
    Console.WriteLine(
        "\n$bytes = New-Object byte[] 32; " +
        "$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create(); " +
        "$rng.GetBytes($bytes); " +
        "$env:Jwt__SecretKey = [Convert]::ToBase64String($bytes); " +
        "$rng.Dispose()");

    Console.ForegroundColor = ConsoleColor.Yellow;
    Console.WriteLine("\nThen start the application again:");

    Console.ForegroundColor = ConsoleColor.Green;
    Console.WriteLine("\ndotnet run --project Piece1.csproj");

    Console.ResetColor();

    return;
}

byte[] keyBytes;

try
{
    keyBytes = Convert.FromBase64String(secretKey);
}
catch (FormatException)
{
    Console.ForegroundColor = ConsoleColor.Red;
    Console.WriteLine("\nERROR: JWT secret key is not valid Base64.");
    Console.WriteLine("Please generate a new key using the command in README.md.");
    Console.ResetColor();

    return;
}

if (keyBytes.Length != 32)
{
    Console.ForegroundColor = ConsoleColor.Red;
    Console.WriteLine("\nERROR: JWT secret key must be exactly 32 bytes (256 bits).");
    Console.WriteLine("Please generate a new key using the command in README.md.");
    Console.ResetColor();

    return;
}

// Microsoft Entra ID settings (from configuration / environment variables, never hardcoded).
var entraTenantId = builder.Configuration["AzureAd:TenantId"];
var entraClientId = builder.Configuration["AzureAd:ClientId"];
var entraAudience = builder.Configuration["AzureAd:Audience"]; // Application ID URI

// Entra is only routed to when it is configured; otherwise every token goes to Internal.
var entraEnabled =
    !string.IsNullOrWhiteSpace(entraTenantId) &&
    !string.IsNullOrWhiteSpace(entraClientId);

// v2.0 access tokens use the first issuer, v1.0 access tokens the second.
string[] entraIssuers = entraEnabled
    ?
    [
        $"https://login.microsoftonline.com/{entraTenantId}/v2.0",
        $"https://sts.windows.net/{entraTenantId}/"
    ]   
    : [];

// v2.0 access tokens carry the Client ID as aud, v1.0 tokens the Application ID URI.
string[] entraAudiences = new[] { entraClientId, entraAudience }
    .Where(a => !string.IsNullOrWhiteSpace(a))
    .Select(a => a!)
    .ToArray();

const string EntraRequiredScope = "access_as_user";

// Configure JWT authentication.
builder.Services
    .AddAuthentication("Smart")
    .AddPolicyScheme("Smart", "Select JWT scheme", options =>
{
    // Reads (without validating) the token's iss claim only to choose a scheme;
    // the selected scheme performs full signature, issuer, audience and lifetime validation.
    options.ForwardDefaultSelector = context =>
    {
        string? authorization = context.Request.Headers.Authorization;

        if (entraEnabled &&
            authorization?.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) == true)
        {
            var token = authorization["Bearer ".Length..].Trim();
            var handler = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler();

            if (handler.CanReadToken(token) &&
                entraIssuers.Contains(
                    handler.ReadJwtToken(token).Issuer,
                    StringComparer.OrdinalIgnoreCase))
            {
                return "Entra";
            }
        }

        return "Internal";
    };
})
    .AddJwtBearer("Internal", options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(keyBytes),

            ValidateIssuer = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],

            ValidateAudience = true,
            ValidAudience = builder.Configuration["Jwt:Audience"],

            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero
        };
    })
    .AddJwtBearer("Entra", options =>
{
    // Signing keys are discovered from the tenant's OpenID Connect metadata.
    options.Authority =
        $"https://login.microsoftonline.com/{entraTenantId}/v2.0";

    // Keep Entra claim names as issued (scp, oid, tid) instead of mapping them.
    options.MapInboundClaims = false;

    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidIssuers = entraIssuers,

        ValidateAudience = true,
        ValidAudiences = entraAudiences,

        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,

        NameClaimType = "name"
    };

    options.Events = new JwtBearerEvents
    {
        // Only delegated access tokens for this API carry scp=access_as_user.
        // ID tokens (and app-only tokens) have no scp claim, so they are rejected here.
        OnTokenValidated = context =>
        {
            var scopes = context.Principal?.FindFirst("scp")?.Value
                .Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? [];

            if (!scopes.Contains(EntraRequiredScope))
            {
                context.Fail(
                    $"Token is not a delegated access token with the '{EntraRequiredScope}' scope.");
            }

            return Task.CompletedTask;
        }
    };
});

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("EntraOnly", policy =>
    {
        policy.AddAuthenticationSchemes("Entra");
        policy.RequireAuthenticatedUser();
    });
});

var app = builder.Build();

app.UseMiddleware<ExceptionHandlingMiddleware>();

app.UseAuthentication();
app.UseAuthorization();

app.MapAuthEndpoints();
app.MapQuoteEndpoints();
app.MapCollectionEndpoints();

await app.ApplyMigrationsAsync(app.Lifetime.ApplicationStopping);

// Create test user only in Development environment.
if (app.Environment.IsDevelopment())
{
    using (var scope = app.Services.CreateScope())
    {
        var db = scope.ServiceProvider
            .GetRequiredService<QuotesDbContext>();

        const string email = "test@piece7.local";
        const string password = "Test@12345";

        var userExists = await db.Users
            .AnyAsync(u => u.Email == email);

        if (!userExists)
        {
            var passwordHash =
                BCrypt.Net.BCrypt.HashPassword(password);

            db.Users.Add(new User(email, passwordHash));

            await db.SaveChangesAsync();
        }
    }
}

app.Run();

public partial class Program;
